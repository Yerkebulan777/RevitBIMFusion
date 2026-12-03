using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Globalization;

namespace ClashWorksModule.Revit;

internal static class ClashOpeningTask
{
    private sealed record Placement(XYZ Point, double Width, double Height, double Thickness);

    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const string PairField = "SourceHostPair";
    private static readonly Guid _schemaId = new("625f915e-d269-4498-8cb5-df72ad6a1453");
    private static readonly Guid _widthId = new("8f2e4f93-9472-4941-a65d-0ac468fd6a5d");
    private static readonly Guid _heightId = new("da753fe3-ecfa-465b-9a2c-02f55d0c2ff1");
    private static readonly Guid _thicknessId = new("293f055d-6939-4611-87b7-9a50d0c1f50e");
    private static readonly Guid _baseLevelId = new("9f5f7e49-616e-436f-9acc-5305f34b6933");
    private static readonly Guid _offsetId = new("515dc061-93ce-40e4-859a-e29224d80a10");
    private static readonly Guid _loadBearingId = new("755e4dbe-bf9c-4a6c-abf4-0aed4cb80a17");

    public static string Run(UIDocument uiDocument, IntPtr owner, ClashOpeningElement first, ClashOpeningElement second)
    {
        ClashOpeningElement host = first.Element is Wall or Floor ? first : second;
        ClashOpeningElement source = ReferenceEquals(host, first) ? second : first;
        if (host.Element is not (Wall or Floor) || !TryGetService(source.Element, out bool isPipe))
        {
            return "Для задания выберите коллизию стены или перекрытия с трубой, воздуховодом, фасонной частью или арматурой.";
        }

        Document document = uiDocument.Document;
        string pair = $"{source.Key}\n{host.Key}";
        using Schema? schema = Schema.Lookup(_schemaId);
        if (schema is not null && FindTaggedTask(document, schema, pair) is { } previous)
        {
            return $"Для этой пары уже есть задание (ID {ElementIdHelper.GetRaw(previous.Id)}). Проверьте его размеры.";
        }

        bool isWall = host.Element is Wall;
        string familyName = isWall ? "Пересечение_Стена_Прямоугольное" : "Пересечение_Плита_Прямоугольное";
        FamilySymbol[] symbols = new FilteredElementCollector(document).OfClass(typeof(FamilySymbol))
            .OfCategory(BuiltInCategory.OST_GenericModel).Cast<FamilySymbol>()
            .Where(symbol => symbol.FamilyName == familyName && symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
            .ToArray();
        if (symbols.Length == 0)
        {
            return $"Загрузите в проект семейство задания GloryHole «{familyName}».";
        }

        using Transform frame = ClashOpeningGeometry.CreateFrame(host, source);
        var depth = ClashOpeningGeometry.MeasureHostDepth(host, frame);
        Box3D body = ClashOpeningGeometry.MeasureSource(source, host, frame, depth);
        Level level = ResolveLevel(document, host);

        var dialog = new ClashOpeningTaskDialog(owner, symbols, isWall, isPipe);
        if (dialog.ShowDialog() != true || dialog.Options is not { } options)
        {
            return "Создание задания отменено.";
        }

        double slabOverhang = isWall ? 0 : UnitManager.MmToFoot(50);
        double minDepth = depth.Min - slabOverhang;
        double maxDepth = depth.Max + slabOverhang;
        var required = new Box3D(body.MinX - options.Clearance, body.MinY - options.Clearance, minDepth,
            body.MaxX + options.Clearance, body.MaxY + options.Clearance, maxDepth);
        Box3D sized = ClashOpeningSizing.Size(required, level.ProjectElevation, options.SizeStep, options.ElevationStep, isWall);
        var origin = new XYZ((sized.MinX + sized.MaxX) / 2, isWall ? sized.MinY : (sized.MinY + sized.MaxY) / 2,
            isWall ? (sized.MinZ + sized.MaxZ) / 2 : sized.MaxZ);
        XYZ point = frame.OfPoint(origin);
        var placement = new Placement(point, sized.MaxX - sized.MinX, sized.MaxY - sized.MinY, sized.MaxZ - sized.MinZ);
        var context = new TaskContext(options.Symbol, level, slabOverhang, pair, placement);
        return Place(document, host.Element, frame, required, context);
    }

    private sealed record TaskContext(FamilySymbol Symbol, Level Level, double SlabOverhang, string Pair, Placement Placement)
    {
        public double Offset => Placement.Point.Z - Level.ProjectElevation - SlabOverhang;
    }

    private static string Place(Document document, Element host, Transform frame, Box3D required, TaskContext context)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        bool isWall = host is Wall;
        Placement placement = context.Placement;
        using var transaction = new Transaction(document, "Создать задание на отверстие");
        if (transaction.Start() != TransactionStatus.Started)
        {
            return "Revit не смог начать транзакцию для создания задания.";
        }

        var failures = new RollBackTaskFailures();
        FailureHandlingOptions handling = transaction.GetFailureHandlingOptions()
            .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true);
        transaction.SetFailureHandlingOptions(handling);
        ElementId id;
        using (var insertion = new SubTransaction(document))
        {
            if (insertion.Start() != TransactionStatus.Started)
            {
                throw new ClashOpeningException("Revit не смог начать вставку задания.");
            }

            FamilyInstance task = Insert(document, host, frame, placement, context);
            using Transform toOpening = frame.Inverse;
            Box3D? taskBox = ReadTaskBox(task, frame, toOpening, isWall);
            if (task.LevelId != context.Level.Id || taskBox is not { } actual || !Covers(actual, required)
                || ((LocationPoint)task.Location).Point.DistanceTo(placement.Point) > Tolerance
                || !MatchesDimensions(task, context))
            {
                throw new ClashOpeningException("Задание отменено. После пересчёта проверьте тип семейства, его оси и параметры размеров.");
            }
            if (ClashOpeningGeometry.MeasureTask(task, toOpening) is not { } solidBox || !Covers(solidBox, required))
            {
                throw new ClashOpeningException("Тело задания не покрывает требуемый габарит. Выберите семейство задания для этой конструкции.");
            }

            FamilyInstance? duplicate = FindSpatialDuplicate(document, task, frame, actual, isWall);
            if (duplicate is not null)
            {
                string duplicateId = ElementIdHelper.GetRaw(duplicate.Id).ToString(CultureInfo.InvariantCulture);
                insertion.RollBack();
                transaction.RollBack();
                return $"Рядом уже есть совпадающее или покрывающее задание (ID {duplicateId}).";
            }

            using var entity = new Entity(schema);
            entity.Set(PairField, context.Pair);
            task.SetEntity(entity);
            id = task.Id;
            if (insertion.Commit() != TransactionStatus.Committed)
            {
                throw new ClashOpeningException("Revit отменил вставку задания.");
            }
        }

        if (transaction.Commit() != TransactionStatus.Committed)
        {
            return failures.Reason is { } reason
                ? $"Revit отменил создание задания. {reason}"
                : "Revit отменил создание задания. Проверьте семейство и доступ на запись.";
        }
        double widthMm = UnitManager.FootToMm(placement.Width, 1);
        double heightMm = UnitManager.FootToMm(placement.Height, 1);
        double thicknessMm = UnitManager.FootToMm(placement.Thickness, 1);
        return $"Задание создано (ID {ElementIdHelper.GetRaw(id)}), {widthMm:0.#} × {heightMm:0.#} × {thicknessMm:0.#} мм.";
    }

    private static FamilyInstance Insert(Document document, Element host, Transform frame, Placement placement, TaskContext context)
    {
        if (!context.Symbol.IsActive)
        {
            context.Symbol.Activate();
        }

        FamilyInstance task = document.Create.NewFamilyInstance(placement.Point, context.Symbol, context.Level, StructuralType.NonStructural)
            ?? throw new ClashOpeningException("Revit не смог разместить выбранный тип семейства.");
        SetLength(task, _widthId, placement.Width, "Ширина");
        SetLength(task, _heightId, placement.Height, "Высота");
        SetLength(task, _thicknessId, placement.Thickness, "Толщина");
        document.Regenerate();

        if (task.Location is not LocationPoint location)
        {
            throw new ClashOpeningException("У выбранного семейства нет точки вставки.");
        }
        XYZ shift = placement.Point - location.Point;
        if (shift.GetLength() > Tolerance)
        {
            ElementTransformUtils.MoveElement(document, task.Id, shift);
        }

        XYZ facing = host is Wall ? frame.BasisZ : frame.BasisY;
        double angle = task.FacingOrientation.AngleOnPlaneTo(facing, XYZ.BasisZ);
        if (Math.Abs(angle) > Tolerance)
        {
            using Line axis = Line.CreateUnbound(placement.Point, XYZ.BasisZ);
            ElementTransformUtils.RotateElement(document, task.Id, axis, angle);
        }
        SetLength(task, _baseLevelId, context.Level.Elevation, "Базовый уровень");
        SetLength(task, _offsetId, context.Offset, "Смещение");
        SetLoadBearing(task, host);
        document.Regenerate();
        return task;
    }

    private static Level ResolveLevel(Document document, ClashOpeningElement host)
    {
        if (host.Element.Document.GetElement(host.Element.LevelId) is not Level sourceLevel)
        {
            throw new ClashOpeningException("Не удалось определить базовый уровень конструкции.");
        }
        if (host.ToProject is not { } transform)
        {
            return sourceLevel;
        }

        var sourceElev = new XYZ(0, 0, sourceLevel.ProjectElevation);
        double linkedElevation = transform.OfPoint(sourceElev).Z;
        return new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(level => Math.Abs(level.ProjectElevation - linkedElevation))
            .ThenBy(level => !string.Equals(level.Name, sourceLevel.Name, StringComparison.OrdinalIgnoreCase))
            .ThenBy(level => level.ProjectElevation)
            .FirstOrDefault() ?? throw new ClashOpeningException("В активном проекте нет уровня для задания.");
    }

    private static bool TryGetService(Element element, out bool isPipe)
    {
        ElementId? category = element.Category?.Id;
        isPipe = category == BuiltInCategory.OST_PipeCurves.ToElementId() || category == BuiltInCategory.OST_PipeFitting.ToElementId()
            || category == BuiltInCategory.OST_PipeAccessory.ToElementId();
        return isPipe || category == BuiltInCategory.OST_DuctCurves.ToElementId()
            || category == BuiltInCategory.OST_DuctFitting.ToElementId() || category == BuiltInCategory.OST_DuctAccessory.ToElementId();
    }

    private static void SetLength(FamilyInstance task, Guid id, double value, string label)
    {
        Parameter? parameter = task.get_Parameter(id);
        if (parameter is not { StorageType: StorageType.Double, IsReadOnly: false })
        {
            throw new ClashOpeningException($"В семействе требуется редактируемый общий параметр «{label}» GloryHole.");
        }
        _ = parameter.Set(value);
    }

    private static void SetLoadBearing(FamilyInstance task, Element host)
    {
        Parameter? bearing = task.get_Parameter(_loadBearingId);
        if (bearing is { StorageType: StorageType.Integer, IsReadOnly: false })
        {
            BuiltInParameter structural = host is Wall ? BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT : BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL;
            _ = bearing.Set(host.get_Parameter(structural)?.AsInteger() == 1 ? 1 : 0);
        }
    }

    private static double ReadLength(FamilyInstance task, Guid id) =>
        task.get_Parameter(id) is { StorageType: StorageType.Double } parameter ? parameter.AsDouble() : double.NaN;

    private static bool MatchesDimensions(FamilyInstance task, TaskContext context) =>
        Math.Abs(ReadLength(task, _widthId) - context.Placement.Width) <= Tolerance
        && Math.Abs(ReadLength(task, _heightId) - context.Placement.Height) <= Tolerance
        && Math.Abs(ReadLength(task, _thicknessId) - context.Placement.Thickness) <= Tolerance
        && Math.Abs(ReadLength(task, _baseLevelId) - context.Level.Elevation) <= Tolerance
        && Math.Abs(ReadLength(task, _offsetId) - context.Offset) <= Tolerance;

    private static Box3D? ReadTaskBox(FamilyInstance task, Transform frame, Transform toOpening, bool isWall)
    {
        if (task.Location is not LocationPoint point)
        {
            return null;
        }
        using Transform transform = task.GetTransform();
        XYZ facing = isWall ? frame.BasisZ : frame.BasisY;
        if (task.HandOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance
            || task.FacingOrientation.CrossProduct(facing).GetLength() > Tolerance
            || !transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance))
        {
            return null;
        }

        double width = ReadLength(task, _widthId);
        double height = ReadLength(task, _heightId);
        double thickness = ReadLength(task, _thicknessId);
        if (!(width > 0 && height > 0 && thickness > 0))
        {
            return null;
        }
        XYZ local = toOpening.OfPoint(point.Point);
        double minY = isWall ? local.Y : local.Y - height / 2;
        double minZ = isWall ? local.Z - thickness / 2 : local.Z - thickness;
        return new Box3D(local.X - width / 2, minY, minZ, local.X + width / 2, minY + height, minZ + thickness);
    }

    private static bool Covers(Box3D outer, Box3D inner) =>
        outer.MinX <= inner.MinX + Tolerance && outer.MaxX >= inner.MaxX - Tolerance
        && outer.MinY <= inner.MinY + Tolerance && outer.MaxY >= inner.MaxY - Tolerance
        && outer.MinZ <= inner.MinZ + Tolerance && outer.MaxZ >= inner.MaxZ - Tolerance;

    private static FamilyInstance? FindSpatialDuplicate(Document document, FamilyInstance task, Transform frame, Box3D actual, bool isWall)
    {
        using Transform toOpening = frame.Inverse;
        ElementId familyId = task.Symbol.Family.Id;
        var position = (LocationPoint)task.Location;
        foreach (FamilyInstance candidate in new FilteredElementCollector(document).OfClass(typeof(FamilyInstance))
            .OfCategory(BuiltInCategory.OST_GenericModel).Cast<FamilyInstance>())
        {
            if (candidate.Id == task.Id || candidate.Symbol.Family.Id != familyId
                || ReadTaskBox(candidate, frame, toOpening, isWall) is not { } existing)
            {
                continue;
            }
            if (Covers(existing, actual) || ((LocationPoint)candidate.Location).Point.DistanceTo(position.Point) <= Tolerance)
            {
                return candidate;
            }
        }
        return null;
    }

    private static FamilyInstance? FindTaggedTask(Document document, Schema schema, string pair)
    {
        using var tagged = new ExtensibleStorageFilter(schema.GUID);
        foreach (FamilyInstance task in new FilteredElementCollector(document).WherePasses(tagged).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
        {
            using Entity entity = task.GetEntity(schema);
            if (entity.IsValid() && entity.Get<string>(PairField) == pair)
            {
                return task;
            }
        }
        return null;
    }

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, "RevitBIMFusionClashOpeningTask");
        using FieldBuilder pair = builder.AddSimpleField(PairField, typeof(string));
        return builder.Finish();
    }

    private sealed class RollBackTaskFailures : IFailuresPreprocessor
    {
        public string? Reason { get; private set; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failures)
        {
            foreach (FailureMessageAccessor message in failures.GetFailureMessages())
            {
                FailureDefinitionId id = message.GetFailureDefinitionId();
                if (message.GetSeverity() >= FailureSeverity.Error
                    || id == BuiltInFailures.OverlapFailures.DuplicateInstances || id == BuiltInFailures.PerformanceFailures.DuplicateInstances)
                {
                    Reason = message.GetDescriptionText();
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            }
            return FailureProcessingResult.Continue;
        }
    }
}
