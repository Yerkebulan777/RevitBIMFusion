using Autodesk.Revit.DB;
using CommonUtils.Logger;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Services.Revit;

/// <summary>
/// Считывает текстовые параметры из документа Revit для отображения в интерфейсе.
/// </summary>
public sealed class RevitParameterProvider : IRevitParameterProvider
{
    private readonly IModuleLogger _logger;

    public RevitParameterProvider(IModuleLogger logger)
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
                _logger.Warning("Attempted to read parameters from an invalid Revit document.");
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
            _logger.Error(ex, "Failed to load Revit text parameters.");
            throw;
        }

        return parameters;
    }
}