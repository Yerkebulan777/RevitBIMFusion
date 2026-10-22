using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using DrawingExportModule.Models;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text;

namespace DrawingExportModule.Services;

internal sealed class ProjectParameterFopExporter(ILogger logger)
{
    public void Export(Document document, Application application, string filePath)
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
            File.WriteAllText(temporaryPath, FopSerializer.Serialize(definitions), FopSerializer.FileEncoding);
            EnsureReadable(application, temporaryPath);
            // Revit can keep the shared-parameter file open after OpenSharedParameterFile; copy instead of
            // moving so that a held handle cannot fail the export. The .md is written afterwards, so a
            // torn FOP never looks fresh.
            File.Copy(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning);
        }

        logger.LogInformation("Экспортирован ФОП с {ParameterCount} параметрами в {FilePath}", definitions.Count, filePath);
    }

    private static void EnsureReadable(Application application, string filePath)
    {
        string originalPath = application.SharedParametersFilename;

        try
        {
            application.SharedParametersFilename = filePath;

            if (application.OpenSharedParameterFile() is null)
            {
                throw new InvalidOperationException("Revit не распознал сформированный ФОП.");
            }
        }
        finally
        {
            application.SharedParametersFilename = originalPath;
        }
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

        return dataType == SpecTypeId.Boolean.YesNo
            ? "YESNO"
            : dataType == SpecTypeId.String.Url
            ? "URL"
            : dataType == SpecTypeId.String.MultilineText
            ? "MULTILINETEXT"
            : dataType == SpecTypeId.Reference.Material
            ? "MATERIAL"
            : dataType == SpecTypeId.Reference.Image
            ? "IMAGE"
            : dataType == SpecTypeId.Reference.LoadClassification
            ? "LOADCLASSIFICATION"
            : dataType == SpecTypeId.Reference.FillPattern
            ? "FILLPATTERN"
            : dataType == SpecTypeId.Int.NumberOfPoles ? "NUMBEROFPOLES" : UnitUtils.GetTypeCatalogStringForSpec(dataType);
    }
#endif
}
