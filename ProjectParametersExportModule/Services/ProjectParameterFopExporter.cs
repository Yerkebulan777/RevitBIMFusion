using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using ProjectParametersExportModule.Models;
using System.Globalization;
using System.Text;

namespace ProjectParametersExportModule.Services;

/// <summary>Экспортирует общие параметры проекта в ФОП Revit.</summary>
public sealed class ProjectParameterFopExporter(ILogger<ProjectParameterFopExporter> logger)
{
    /// <summary>Сохраняет общие параметры проекта в проверенный Revit ФОП.</summary>
    public ProjectParameterExportResult Export(Document document, Application application, string filePath)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (application is null)
        {
            throw new ArgumentNullException(nameof(application));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Не указан путь к ФОП.", nameof(filePath));
        }

        IReadOnlyDictionary<Guid, string> sourceDataCategories = FamilyTypeDataCategoryReader.Read(application.SharedParametersFilename);
        IReadOnlyList<SharedParameterDefinition> definitions = CollectDefinitions(document, sourceDataCategories);
        string temporaryPath = Path.Combine(
            Path.GetDirectoryName(filePath) ?? throw new InvalidOperationException("Не удалось определить папку для ФОП."),
            $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(temporaryPath, FopSerializer.Serialize(definitions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            FopFileValidator.EnsureReadable(application, temporaryPath);
            File.Copy(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        logger.LogInformation("Экспортирован ФОП с {ParameterCount} параметрами в {FilePath}", definitions.Count, filePath);
        return new ProjectParameterExportResult(definitions.Count, filePath);
    }

    private static IReadOnlyList<SharedParameterDefinition> CollectDefinitions(Document document, IReadOnlyDictionary<Guid, string> sourceDataCategories)
    {
        var definitions = new List<SharedParameterDefinition>();
        DefinitionBindingMapIterator iterator = document.ParameterBindings.ForwardIterator();
        iterator.Reset();

        while (iterator.MoveNext())
        {
            if (iterator.Key is InternalDefinition internalDefinition
                && document.GetElement(internalDefinition.Id) is SharedParameterElement sharedParameter)
            {
                definitions.Add(CreateDefinition(internalDefinition, sharedParameter, sourceDataCategories));
            }
        }

        return definitions;
    }

    private static SharedParameterDefinition CreateDefinition(InternalDefinition definition, SharedParameterElement sharedParameter, IReadOnlyDictionary<Guid, string> sourceDataCategories)
    {
#if REVIT2019
        string dataType;
        string dataCategory = string.Empty;
        if (definition.ParameterType == ParameterType.FamilyType)
        {
            if (!sourceDataCategories.TryGetValue(sharedParameter.GuidValue, out string? familyTypeCategory))
            {
                throw new InvalidOperationException($"Параметр \"{definition.Name}\" типа Family Type не содержит DATACATEGORY в подключённом ФОП.");
            }

            dataType = "FAMILYTYPE";
            dataCategory = familyTypeCategory;
        }
        else
        {
            dataType = GetLegacyDataType(definition.ParameterType);
        }

        return new SharedParameterDefinition(sharedParameter.GuidValue, definition.Name, dataType, dataCategory, LabelUtils.GetLabelFor(definition.ParameterGroup), true, string.Empty, true, false);
#else
        ForgeTypeId spec = definition.GetDataType();
        string dataType;
        string dataCategory = string.Empty;
        if (Category.IsBuiltInCategory(spec))
        {
            dataType = "FAMILYTYPE";
            dataCategory = ((int)Category.GetBuiltInCategory(spec)).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            dataType = GetModernDataType(spec);
        }

        return new SharedParameterDefinition(sharedParameter.GuidValue, definition.Name, dataType, dataCategory, LabelUtils.GetLabelForGroup(definition.GetGroupTypeId()), true, string.Empty, true, false);
#endif
    }

#if REVIT2019
    private static string GetLegacyDataType(ParameterType parameterType) => parameterType switch
    {
        ParameterType.Text => "TEXT",
        ParameterType.Integer => "INTEGER",
        ParameterType.Number => "NUMBER",
        ParameterType.Length => "LENGTH",
        ParameterType.Area => "AREA",
        ParameterType.Volume => "VOLUME",
        ParameterType.Angle => "ANGLE",
        ParameterType.YesNo => "YESNO",
        ParameterType.Material => "MATERIAL",
        ParameterType.URL => "URL",
        ParameterType.MultilineText => "MULTILINETEXT",
        ParameterType.Image => "IMAGE",
        ParameterType.LoadClassification => "LOADCLASSIFICATION",
        ParameterType.NumberOfPoles => "NUMBEROFPOLES",
        _ => ToFopToken(parameterType.ToString()),
    };

    private static string ToFopToken(string parameterType)
    {
        var token = new StringBuilder(parameterType.Length + 8);

        for (int index = 0; index < parameterType.Length; index++)
        {
            char current = parameterType[index];
            bool isWordBoundary = index > 0
                && char.IsUpper(current)
                && (char.IsLower(parameterType[index - 1])
                    || (char.IsUpper(parameterType[index - 1])
                        && index < parameterType.Length - 1
                        && char.IsLower(parameterType[index + 1])));

            if (isWordBoundary)
            {
                _ = token.Append('_');
            }

            _ = token.Append(char.ToUpperInvariant(current));
        }

        return token.ToString();
    }
#else
    private static string GetModernDataType(ForgeTypeId dataType)
    {
        if (dataType == SpecTypeId.String.Text)
        {
            return "TEXT";
        }

        if (dataType == SpecTypeId.Int.Integer)
        {
            return "INTEGER";
        }

        if (dataType == SpecTypeId.Boolean.YesNo)
        {
            return "YESNO";
        }

        if (dataType == SpecTypeId.String.Url)
        {
            return "URL";
        }

        if (dataType == SpecTypeId.String.MultilineText)
        {
            return "MULTILINETEXT";
        }

        if (dataType == SpecTypeId.Reference.Material)
        {
            return "MATERIAL";
        }

        if (dataType == SpecTypeId.Reference.Image)
        {
            return "IMAGE";
        }

        if (dataType == SpecTypeId.Reference.LoadClassification)
        {
            return "LOADCLASSIFICATION";
        }

        if (dataType == SpecTypeId.Reference.FillPattern)
        {
            return "FILLPATTERN";
        }

        if (dataType == SpecTypeId.Int.NumberOfPoles)
        {
            return "NUMBEROFPOLES";
        }

        return UnitUtils.GetTypeCatalogStringForSpec(dataType);
    }
#endif
}
