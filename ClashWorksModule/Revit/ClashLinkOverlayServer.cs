using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace ClashWorksModule.Revit;

internal sealed class ClashLinkOverlayServer : IDirectContext3DServer, IDisposable
{
    private sealed record OverlayScene(long Version, Document Document, ElementId ViewId, ClashOverlayGeometry Geometry);

    private sealed class GpuChunk(VertexBuffer vertexBuffer, int vertexCount, IndexBuffer indexBuffer, int indexCount, int primitiveCount) : IDisposable
    {
        public VertexBuffer VertexBuffer { get; } = vertexBuffer;
        public int VertexCount { get; } = vertexCount;
        public IndexBuffer IndexBuffer { get; } = indexBuffer;
        public int IndexCount { get; } = indexCount;
        public int PrimitiveCount { get; } = primitiveCount;

        public bool IsValid() =>
            VertexBuffer.IsValidObject && VertexBuffer.IsValid()
            && IndexBuffer.IsValidObject && IndexBuffer.IsValid();

        public void Dispose()
        {
            if (VertexBuffer.IsValidObject)
            {
                VertexBuffer.Dispose();
            }
            if (IndexBuffer.IsValidObject)
            {
                IndexBuffer.Dispose();
            }
        }
    }

    private const int MaxTrianglesPerChunk = 20_000;
    private const int MaxSegmentsPerChunk = 30_000;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashLinkOverlayServer>();
    private static readonly Guid _serverId = new("8F2A91B4-6E3D-4C7A-9B12-4D8E7F1A5C20");

    private readonly object _sync = new();
    private readonly object _gpuSync = new();
    private readonly List<GpuChunk> _triangleChunks = [];
    private readonly List<GpuChunk> _lineChunks = [];

    private OverlayScene? _scene;
    private long _nextVersion;
    private long _uploadedVersion;
    private long _failedVersion;
    private long _lastFailedLogVersion;
    private bool _registered;

    private VertexFormat? _triangleFormat;
    private EffectInstance? _triangleShadedEffect;
    private EffectInstance? _triangleFlatEffect;
    private VertexFormat? _lineFormat;
    private EffectInstance? _lineEffect;

    public void SetScene(Document document, ElementId viewId, ClashOverlayGeometry? geometry)
    {
        if (geometry is null)
        {
            Clear();
            return;
        }

        lock (_sync)
        {
            EnsureRegistered();
            _nextVersion++;
            _scene = new OverlayScene(_nextVersion, document, viewId, geometry);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _scene = null;
        }

        DisposeGpuState();
    }

    public void ClearForDocument(Document document)
    {
        bool cleared = false;
        lock (_sync)
        {
            if (_scene is { } scene && scene.Document.Equals(document))
            {
                _scene = null;
                cleared = true;
            }
        }

        if (cleared)
        {
            DisposeGpuState();
        }
    }

    public Guid GetServerId() => _serverId;

    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;

    public string GetName() => "RevitBIMFusion ClashWorks Overlay";

    public string GetVendorId() => "Development";

    public string GetDescription() => "Highlights linked clash elements and clash intersections in the 3D review view.";

    public string GetApplicationId() => string.Empty;

    public string GetSourceId() => string.Empty;

    public bool UsesHandles() => false;

    public bool UseInTransparentPass(View dBView) => false;

    public bool CanExecute(View dBView)
    {
        if (dBView is not { IsValidObject: true })
        {
            return false;
        }

        OverlayScene? scene;
        lock (_sync)
        {
            scene = _scene;
        }

        return scene is not null
            && scene.Document.IsValidObject
            && dBView.Id == scene.ViewId
            && dBView.Document.Equals(scene.Document);
    }

    public Outline? GetBoundingBox(View dBView)
    {
        if (dBView is not { IsValidObject: true })
        {
            return null;
        }

        OverlayScene? scene;
        lock (_sync)
        {
            scene = _scene;
        }

        if (scene is null || !scene.Document.IsValidObject || dBView.Id != scene.ViewId || !dBView.Document.Equals(scene.Document))
        {
            return null;
        }

        Box3D bounds = scene.Geometry.Bounds;
        return new Outline(
            new XYZ(bounds.MinX, bounds.MinY, bounds.MinZ),
            new XYZ(bounds.MaxX, bounds.MaxY, bounds.MaxZ));
    }

    public void RenderScene(View dBView, DisplayStyle displayStyle)
    {
        if (DrawContext.IsTransparentPass() || DrawContext.IsInterrupted())
        {
            return;
        }

        OverlayScene? scene;
        lock (_sync)
        {
            scene = _scene;
        }

        if (scene is null || dBView is not { IsValidObject: true } || !scene.Document.IsValidObject
            || dBView.Id != scene.ViewId || !dBView.Document.Equals(scene.Document))
        {
            return;
        }

        lock (_gpuSync)
        {
            if (_failedVersion == scene.Version)
            {
                return;
            }

            try
            {
                if (_uploadedVersion != scene.Version || !AreGpuResourcesValid())
                {
                    RebuildGpuResources(scene);
                }

                EffectInstance? triangleEffect = SelectTriangleEffect(displayStyle);
                if (displayStyle != DisplayStyle.Wireframe
                    && _triangleFormat is { IsValidObject: true } triFormat && triFormat.IsValid()
                    && triangleEffect is { IsValidObject: true } && triangleEffect.IsValid())
                {
                    foreach (GpuChunk chunk in _triangleChunks)
                    {
                        if (DrawContext.IsInterrupted())
                        {
                            return;
                        }
                        DrawContext.FlushBuffer(
                            chunk.VertexBuffer, chunk.VertexCount,
                            chunk.IndexBuffer, chunk.IndexCount,
                            triFormat, triangleEffect,
                            PrimitiveType.TriangleList, 0, chunk.PrimitiveCount);
                    }
                }

                if (_lineFormat is { IsValidObject: true } lineFormat && lineFormat.IsValid()
                    && _lineEffect is { IsValidObject: true } lineEffect && lineEffect.IsValid())
                {
                    foreach (GpuChunk chunk in _lineChunks)
                    {
                        if (DrawContext.IsInterrupted())
                        {
                            return;
                        }
                        DrawContext.FlushBuffer(
                            chunk.VertexBuffer, chunk.VertexCount,
                            chunk.IndexBuffer, chunk.IndexCount,
                            lineFormat, lineEffect,
                            PrimitiveType.LineList, 0, chunk.PrimitiveCount);
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                _failedVersion = scene.Version;
                if (_lastFailedLogVersion != scene.Version)
                {
                    _lastFailedLogVersion = scene.Version;
                    string viewName = dBView.IsValidObject ? dBView.Name : "<invalid>";
                    _logger.LogWarning(ex, "DirectContext3D overlay render failed for view {ViewName}", viewName);
                }
                DisposeGpuResources();
                _uploadedVersion = 0;
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _scene = null;
            if (_registered)
            {
                try
                {
                    if (ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) is MultiServerService service)
                    {
                        IList<Guid> activeIds = service.GetActiveServerIds();
                        if (activeIds.Contains(_serverId))
                        {
                            var updated = activeIds.Where(id => id != _serverId).ToList();
                            service.SetActiveServers(updated);
                        }

                        if (service.IsRegisteredServerId(_serverId))
                        {
                            service.RemoveServer(_serverId);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    _logger.LogDebug(ex, "Could not unregister DirectContext3D overlay server during dispose");
                }
                finally
                {
                    _registered = false;
                }
            }
        }

        DisposeGpuState();
    }

    private EffectInstance? SelectTriangleEffect(DisplayStyle displayStyle)
    {
        if (displayStyle is DisplayStyle.HLR or DisplayStyle.FlatColors
            && _triangleFlatEffect is { IsValidObject: true } flat && flat.IsValid()
            && _triangleFormat is { IsValidObject: true } format && flat.MatchesFormat(format))
        {
            return flat;
        }

        return _triangleShadedEffect;
    }

    private void EnsureRegistered()
    {
        if (_registered)
        {
            return;
        }

        if (ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) is not MultiServerService service)
        {
            _logger.LogWarning("DirectContext3DService is unavailable; linked element overlay cannot be registered");
            return;
        }

        if (!service.IsRegisteredServerId(_serverId))
        {
            service.AddServer(this);
        }

        IList<Guid> activeIds = service.GetActiveServerIds();
        if (!activeIds.Contains(_serverId))
        {
            var updated = new List<Guid>(activeIds) { _serverId };
            service.SetActiveServers(updated);
        }

        _registered = true;
    }

    private bool AreGpuResourcesValid()
    {
        if (_triangleChunks.Count > 0)
        {
            if (_triangleFormat is not { IsValidObject: true } || !_triangleFormat.IsValid()
                || _triangleShadedEffect is not { IsValidObject: true } || !_triangleShadedEffect.IsValid()
                || _triangleFlatEffect is not { IsValidObject: true } || !_triangleFlatEffect.IsValid())
            {
                return false;
            }
            foreach (GpuChunk chunk in _triangleChunks)
            {
                if (!chunk.IsValid())
                {
                    return false;
                }
            }
        }

        if (_lineChunks.Count > 0)
        {
            if (_lineFormat is not { IsValidObject: true } || !_lineFormat.IsValid()
                || _lineEffect is not { IsValidObject: true } || !_lineEffect.IsValid())
            {
                return false;
            }
            foreach (GpuChunk chunk in _lineChunks)
            {
                if (!chunk.IsValid())
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void RebuildGpuResources(OverlayScene scene)
    {
        DisposeGpuResources();

        IReadOnlyList<OverlayTriangle> triangles = scene.Geometry.Triangles;
        if (triangles.Count > 0)
        {
            _triangleFormat = new VertexFormat(VertexFormatBits.PositionNormalColored);
            _triangleShadedEffect = CreateShadedTriangleEffect();
            _triangleFlatEffect = CreateFlatTriangleEffect();
            BuildTriangleChunks(triangles);
        }

        IReadOnlyList<OverlaySegment> segments = scene.Geometry.Segments;
        if (segments.Count > 0)
        {
            _lineFormat = new VertexFormat(VertexFormatBits.PositionColored);
            _lineEffect = new EffectInstance(VertexFormatBits.PositionColored);
            _lineEffect.SetTransparency(0.0);
            BuildLineChunks(segments, hasTriangles: triangles.Count > 0);
        }

        _uploadedVersion = scene.Version;
        _failedVersion = 0;
    }

    private static EffectInstance CreateShadedTriangleEffect()
    {
        var effect = new EffectInstance(VertexFormatBits.PositionNormalColored);
        using var red = new Color(220, 0, 0);
        using var ambientRed = new Color(110, 0, 0);
        using var emissiveRed = new Color(70, 0, 0);
        using var specular = new Color(255, 220, 220);

        effect.SetColor(red);
        effect.SetDiffuseColor(red);
        effect.SetAmbientColor(ambientRed);
        effect.SetEmissiveColor(emissiveRed);
        effect.SetSpecularColor(specular);
        effect.SetGlossiness(16.0);
        effect.SetTransparency(0.0);
        return effect;
    }

    private static EffectInstance CreateFlatTriangleEffect()
    {
        var effect = new EffectInstance(VertexFormatBits.PositionColored);
        using var red = new Color(220, 0, 0);
        effect.SetColor(red);
        effect.SetTransparency(0.0);
        return effect;
    }

    private void BuildTriangleChunks(IReadOnlyList<OverlayTriangle> triangles)
    {
        using var redColor = new ColorWithTransparency(220, 0, 0, 0);
        int vertexFloatSize = VertexPositionNormalColored.GetSizeInFloats();
        int indexShortSize = IndexTriangle.GetSizeInShortInts();

        for (int offset = 0; offset < triangles.Count; offset += MaxTrianglesPerChunk)
        {
            int count = Math.Min(MaxTrianglesPerChunk, triangles.Count - offset);
            int vertexCount = count * 3;
            int indexCount = count * 3;
            int vertexBufferSize = vertexCount * vertexFloatSize;
            int indexBufferSize = count * indexShortSize;

            var vertexBuffer = new VertexBuffer(vertexBufferSize);
            var indexBuffer = new IndexBuffer(indexBufferSize);
            try
            {
                vertexBuffer.Map(vertexBufferSize);
                try
                {
                    using VertexStreamPositionNormalColored vStream = vertexBuffer.GetVertexStreamPositionNormalColored();
                    for (int i = 0; i < count; i++)
                    {
                        OverlayTriangle tri = triangles[offset + i];
                        using var v0 = new VertexPositionNormalColored(tri.A, tri.Normal, redColor);
                        using var v1 = new VertexPositionNormalColored(tri.B, tri.Normal, redColor);
                        using var v2 = new VertexPositionNormalColored(tri.C, tri.Normal, redColor);
                        vStream.AddVertex(v0);
                        vStream.AddVertex(v1);
                        vStream.AddVertex(v2);
                    }
                }
                finally
                {
                    vertexBuffer.Unmap();
                }

                indexBuffer.Map(indexBufferSize);
                try
                {
                    using IndexStreamTriangle iStream = indexBuffer.GetIndexStreamTriangle();
                    for (int i = 0; i < count; i++)
                    {
                        int baseIndex = i * 3;
                        using var index = new IndexTriangle(baseIndex, baseIndex + 1, baseIndex + 2);
                        iStream.AddTriangle(index);
                    }
                }
                finally
                {
                    indexBuffer.Unmap();
                }

                _triangleChunks.Add(new GpuChunk(vertexBuffer, vertexCount, indexBuffer, indexCount, count));
            }
            catch
            {
                vertexBuffer.Dispose();
                indexBuffer.Dispose();
                throw;
            }
        }
    }

    private void BuildLineChunks(IReadOnlyList<OverlaySegment> segments, bool hasTriangles)
    {
        uint linkRed = hasTriangles ? 150u : 220u;
        using var linkColor = new ColorWithTransparency(linkRed, 0, 0, 0);
        using var intersectionColor = new ColorWithTransparency(255, 215, 0, 0);
        using var previewColor = new ColorWithTransparency(0, 210, 220, 0);
        int vertexFloatSize = VertexPositionColored.GetSizeInFloats();
        int indexShortSize = IndexLine.GetSizeInShortInts();

        for (int offset = 0; offset < segments.Count; offset += MaxSegmentsPerChunk)
        {
            int count = Math.Min(MaxSegmentsPerChunk, segments.Count - offset);
            int vertexCount = count * 2;
            int indexCount = count * 2;
            int vertexBufferSize = vertexCount * vertexFloatSize;
            int indexBufferSize = count * indexShortSize;

            var vertexBuffer = new VertexBuffer(vertexBufferSize);
            var indexBuffer = new IndexBuffer(indexBufferSize);
            try
            {
                vertexBuffer.Map(vertexBufferSize);
                try
                {
                    using VertexStreamPositionColored vStream = vertexBuffer.GetVertexStreamPositionColored();
                    for (int i = 0; i < count; i++)
                    {
                        OverlaySegment seg = segments[offset + i];
                        ColorWithTransparency color = seg.Kind switch
                        {
                            OverlaySegmentKind.Intersection => intersectionColor,
                            OverlaySegmentKind.OpeningPreview => previewColor,
                            _ => linkColor,
                        };
                        using var vStart = new VertexPositionColored(seg.Start, color);
                        using var vEnd = new VertexPositionColored(seg.End, color);
                        vStream.AddVertex(vStart);
                        vStream.AddVertex(vEnd);
                    }
                }
                finally
                {
                    vertexBuffer.Unmap();
                }

                indexBuffer.Map(indexBufferSize);
                try
                {
                    using IndexStreamLine iStream = indexBuffer.GetIndexStreamLine();
                    for (int i = 0; i < count; i++)
                    {
                        int baseIndex = i * 2;
                        using var index = new IndexLine(baseIndex, baseIndex + 1);
                        iStream.AddLine(index);
                    }
                }
                finally
                {
                    indexBuffer.Unmap();
                }

                _lineChunks.Add(new GpuChunk(vertexBuffer, vertexCount, indexBuffer, indexCount, count));
            }
            catch
            {
                vertexBuffer.Dispose();
                indexBuffer.Dispose();
                throw;
            }
        }
    }

    private void DisposeGpuState()
    {
        lock (_gpuSync)
        {
            DisposeGpuResources();
            _uploadedVersion = 0;
            _failedVersion = 0;
        }
    }

    private void DisposeGpuResources()
    {
        foreach (GpuChunk chunk in _triangleChunks)
        {
            chunk.Dispose();
        }
        _triangleChunks.Clear();

        foreach (GpuChunk chunk in _lineChunks)
        {
            chunk.Dispose();
        }
        _lineChunks.Clear();

        if (_triangleFormat is { IsValidObject: true })
        {
            _triangleFormat.Dispose();
        }
        _triangleFormat = null;

        if (_triangleShadedEffect is { IsValidObject: true })
        {
            _triangleShadedEffect.Dispose();
        }
        _triangleShadedEffect = null;

        if (_triangleFlatEffect is { IsValidObject: true })
        {
            _triangleFlatEffect.Dispose();
        }
        _triangleFlatEffect = null;

        if (_lineFormat is { IsValidObject: true })
        {
            _lineFormat.Dispose();
        }
        _lineFormat = null;

        if (_lineEffect is { IsValidObject: true })
        {
            _lineEffect.Dispose();
        }
        _lineEffect = null;
    }
}
