using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Services.Revit;

/// <summary>
/// Считывает текстовые параметры из документа Revit для отображения в интерфейсе.
/// </summary>
public sealed class RevitParameterProvider : IRevitParameterProvider
{
    private readonly ILogger<RevitParameterProvider> _logger;

    public RevitParameterProvider(ILogger<RevitParameterProvider> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<RevitParameterInfo> GetTextParameters(Document document)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));

        List<RevitParameterInfo> parameters = [];

        try
        {
            if (!document.IsValidObject)
            {
                _logger.LogWarning("Attempted to read parameters from an invalid Revit document.");
                return parameters;
            }

            BindingMap bindingMap = document.ParameterBindings;
            DefinitionBindingMapIterator iterator = bindingMap.ForwardIterator();

            while (iterator.MoveNext())
            {
                if (iterator.Key is InternalDefinition internalDef &&
                    internalDef.BuiltInParameter == BuiltInParameter.INVALID &&
                    internalDef.GetDataType() == SpecTypeId.String.Text)
                {
                    parameters.Add(new RevitParameterInfo(internalDef.Name, internalDef));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load Revit text parameters.");
            throw;
        }

        return parameters;
    }
}
