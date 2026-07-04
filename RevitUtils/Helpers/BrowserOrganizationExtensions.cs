using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;
using System.Reflection;

namespace RevitUtils.Helpers;

/// <summary>Расширения BrowserOrganization для реконструкции правил группировки Project Browser.</summary>
public static class BrowserOrganizationExtensions
{
    /// <summary>Возвращает параметры группировки папок по образцу первого неплейсхолдерного листа.</summary>
    public static IList<FolderOptions> GetFolderOptions(this BrowserOrganization org)
    {
        var options = new List<FolderOptions>();
        if (org is null)
        {
            return options;
        }

        Document doc = org.Document;
        if (doc is null)
        {
            return options;
        }

        ViewSheet? sampleSheet = doc.CollectElements()
            .OfClass<ViewSheet>()
            .Cast<ViewSheet>()
            .FirstOrDefault(sheet => !sheet.IsPlaceholder);

        if (sampleSheet is null)
        {
            return options;
        }

        try
        {
            foreach (FolderItemInfo? item in org.GetFolderItems(sampleSheet.Id))
            {
                ElementId paramId = GetGroupingParamId(item);

                if (paramId is not null && paramId != ElementId.InvalidElementId)
                {
                    options.Add(new FolderOptions { ParameterId = paramId });
                }
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // GetFolderItems может бросать на невалидном элементе — возвращаем накопленные папки.
        }

        return options;
    }

    /// <summary>Возвращает Id параметра группировки для всех версий Revit.</summary>
    private static ElementId GetGroupingParamId(FolderItemInfo info)
    {
        if (info is null)
        {
            return ElementId.InvalidElementId;
        }

        MethodInfo? method = typeof(FolderItemInfo)
            .GetMethod("GetGroupingParameterIdPath", BindingFlags.Public | BindingFlags.Instance);

        if (method is not null)
        {
            try
            {
                object? result = method.Invoke(info, null);

                if (result is IList<ElementId> path && path.Count > 0)
                {
                    return path[path.Count - 1];
                }

                if (result is ElementId singleId)
                {
                    return singleId;
                }
            }
            catch (TargetInvocationException)
            {
            }
        }

        return info.ElementId;
    }
}
