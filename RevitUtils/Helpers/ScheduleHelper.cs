using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class ScheduleHelper
{
    public static ViewSchedule CreateSchedule(Document doc, string name, ElementId categoryId, ILogger? logger = null)
    {
        ViewSchedule? schedule = null;

        using (Transaction t = new(doc, "Создание спецификации"))
        {
            _ = t.Start();

            try
            {
                if (IsScheduleNameUnique(doc, name))
                {
                    schedule = ViewSchedule.CreateSchedule(doc, categoryId);
                    schedule.Name = name;
                }
                else
                {
                    throw new ArgumentException($"Спецификация с именем '{name}' уже существует.");
                }

                _ = t.Commit();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogError(ex, "Failed to create schedule '{ScheduleName}'", name);
                _ = t.RollBack();
                throw;
            }
        }

        return schedule;
    }

    public static ScheduleField? AddField(Document doc, ViewSchedule schedule, BuiltInParameter bip)
    {
        ElementId paramId = new(bip);
        return AddField(doc, schedule, paramId);
    }

    public static ScheduleField? AddField(Document doc, ViewSchedule schedule, ElementId paramId)
    {
        ScheduleDefinition definition = schedule.Definition;

        SchedulableField? schedulableField = definition.GetSchedulableFields().FirstOrDefault(sf => sf.ParameterId == paramId);

        return schedulableField != null ? definition.AddField(schedulableField) : null;
    }

    public static ScheduleField? AddFieldByName(Document doc, ViewSchedule schedule, string paramName)
    {
        ScheduleDefinition definition = schedule.Definition;

        foreach (SchedulableField sf in definition.GetSchedulableFields())
        {
            if (sf.GetName(doc).Equals(paramName, StringComparison.InvariantCultureIgnoreCase))
            {
                return definition.AddField(sf);
            }
        }

        return null;
    }

    public static void AddFilter(ViewSchedule schedule, ScheduleFieldId fieldId, ScheduleFilterType filterType, object value)
    {
        ScheduleDefinition definition = schedule.Definition;
        ScheduleFilter? filter = null;

        if (value is double dVal)
        {
            filter = new ScheduleFilter(fieldId, filterType, dVal);
        }
        else if (value is int iVal)
        {
            filter = new ScheduleFilter(fieldId, filterType, iVal);
        }
        else if (value is string sVal)
        {
            filter = new ScheduleFilter(fieldId, filterType, sVal);
        }
        else if (value is ElementId idVal)
        {
            filter = new ScheduleFilter(fieldId, filterType, idVal);
        }

        if (filter != null)
        {
            definition.AddFilter(filter);
        }
    }

    public static void AddSorting(ViewSchedule schedule, ScheduleFieldId fieldId, bool ascending = true, bool header = false, bool footer = false, bool blankLine = false)
    {
        ScheduleDefinition definition = schedule.Definition;
        ScheduleSortGroupField sortField = new(fieldId)
        {
            SortOrder = ascending ? ScheduleSortOrder.Ascending : ScheduleSortOrder.Descending,

            ShowHeader = header,
            ShowFooter = footer,
            ShowBlankLine = blankLine
        };

        definition.AddSortGroupField(sortField);
    }

    public static void HideField(ViewSchedule schedule, ScheduleField field) => field.IsHidden = true;

    public static void SetItemizeEveryInstance(ViewSchedule schedule, bool enable) => schedule.Definition.IsItemized = enable;

    private static bool IsScheduleNameUnique(Document doc, string name)
    {
        return !new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSchedule))
            .Cast<ViewSchedule>()
            .Any(v => v.Name.Equals(name, StringComparison.InvariantCultureIgnoreCase));
    }
}
