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

    private static IReadOnlyList<SharedParameterDefinition> CollectDefinitions(
        Document document,
        IReadOnlyDictionary<Guid, string> sourceDataCategories)
    {
        var definitions = new List<SharedParameterDefinition>();
        DefinitionBindingMapIterator iterator = document.ParameterBindings.ForwardIterator();
        iterator.Reset();

        while (iterator.MoveNext())
        {
            if (iterator.Key is ExternalDefinition definition)
            {
                definitions.Add(CreateDefinition(definition, sourceDataCategories));
            }
        }

        return definitions;
    }

    private static SharedParameterDefinition CreateDefinition(
        ExternalDefinition definition,
        IReadOnlyDictionary<Guid, string> sourceDataCategories)
    {
#if REVIT2019
        return CreateLegacyDefinition(definition, sourceDataCategories);
#else
        return CreateModernDefinition(definition);
#endif
    }

#if REVIT2019
    private static SharedParameterDefinition CreateLegacyDefinition(
        ExternalDefinition definition,
        IReadOnlyDictionary<Guid, string> sourceDataCategories)
    {
        if (definition.ParameterType == ParameterType.FamilyType)
        {
            if (!sourceDataCategories.TryGetValue(definition.GUID, out string? dataCategory))
            {
                throw new InvalidOperationException($"Параметр \"{definition.Name}\" типа Family Type не содержит DATACATEGORY в подключённом ФОП.");
            }

            return CreateDefinition(definition, "FAMILYTYPE", dataCategory);
        }

        return CreateDefinition(definition, GetLegacyDataType(definition.ParameterType), string.Empty);
    }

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
#else
    private static SharedParameterDefinition CreateModernDefinition(ExternalDefinition definition)
    {
        ForgeTypeId dataType = definition.GetDataType();

        if (Category.IsBuiltInCategory(dataType))
        {
            int categoryId = (int)Category.GetBuiltInCategory(dataType);
            return CreateDefinition(definition, "FAMILYTYPE", categoryId.ToString(CultureInfo.InvariantCulture));
        }

        return CreateDefinition(definition, GetModernDataType(dataType), string.Empty);
    }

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

    private static SharedParameterDefinition CreateDefinition(ExternalDefinition definition, string dataType, string dataCategory) => new(
        definition.GUID,
        definition.Name,
        dataType,
        dataCategory,
        definition.OwnerGroup.Name,
        definition.Visible,
        definition.Description,
        definition.UserModifiable,
        definition.HideWhenNoValue);

#if REVIT2019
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
#endif
}
