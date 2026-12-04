using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using RevitUtils.Helpers;
using System.Text.RegularExpressions;

namespace DrawingExportModule.Services;

internal static class PdfSheetContents
{
    private static readonly Regex DetailName = new(
        @"\b(?:узел|узлы|түйін|detail)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static PdfAlbumSheet Collect(ViewSheet sheet, string sourcePath, IReadOnlyList<ElementId> hiddenIds)
    {
        Document doc = sheet.Document;
        List<PdfSheetEntry> entries = [];
        HashSet<ElementId> hidden = [.. hiddenIds];
        (double X, double Y) origin = GetSheetOrigin(sheet);
        var filter = new LogicalOrFilter(
        [
            new ElementClassFilter(typeof(Viewport)),
            new ElementClassFilter(typeof(ScheduleSheetInstance)),
            new ElementClassFilter(typeof(PanelScheduleSheetInstance)),
            new ElementCategoryFilter(BuiltInCategory.OST_RasterImages),
        ]);

        using var placements = new FilteredElementCollector(doc, sheet.Id);
        foreach (Element element in placements.WherePasses(filter).WhereElementIsNotElementType())
        {
            if (hidden.Contains(element.Id))
            {
                continue;
            }

            switch (element)
            {
                case Viewport viewport:
                    AddViewportEntries(doc, viewport, origin, entries);
                    break;
                case ScheduleSheetInstance schedule when !schedule.IsTitleblockRevisionSchedule:
                    string scheduleName = doc.GetElement(schedule.ScheduleId)?.Name ?? schedule.Name;
                    entries.Add(CreateEntry(scheduleName, PdfSheetEntryKind.Table, schedule, sheet, origin));
                    break;
                case ScheduleSheetInstance:
                    break;
                case PanelScheduleSheetInstance panel:
                    string panelName = doc.GetElement(panel.ScheduleId)?.Name ?? panel.Name;
                    entries.Add(CreateEntry(panelName, PdfSheetEntryKind.Table, panel, sheet, origin));
                    break;
                default:
                    string imageName = GetImageName(doc, element);
                    entries.Add(CreateEntry(imageName, PdfSheetEntryKind.Figure, element, sheet, origin));
                    break;
            }
        }

        return new PdfAlbumSheet(sheet.SheetNumber, sheet.Name, sourcePath, entries);
    }

    private static void AddViewportEntries(
        Document doc, Viewport viewport, (double X, double Y) origin, List<PdfSheetEntry> entries)
    {
        if (doc.GetElement(viewport.ViewId) is not View view)
        {
            return;
        }

        string? caption = view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString();
        string viewName = view.Name;
        string title = string.IsNullOrWhiteSpace(caption) ? viewName : caption!;
        using Outline bounds = viewport.GetBoxOutline();
        PdfSheetEntryKind kind = PdfSheetEntryKind.View | PdfSheetEntryKind.Figure;
        if (view.ViewType == ViewType.Detail || DetailName.IsMatch(title) || (title != viewName && DetailName.IsMatch(viewName)))
        {
            kind |= PdfSheetEntryKind.Detail;
        }

        PdfSheetEntry viewEntry = CreateEntry(title, kind, bounds.MaximumPoint, origin);
        entries.Add(viewEntry);

        if (!FilteredElementCollector.IsViewValidForElementIteration(doc, view.Id))
        {
            return;
        }

        using var images = new FilteredElementCollector(doc, view.Id);
        foreach (Element image in images.OfCategory(BuiltInCategory.OST_RasterImages).WhereElementIsNotElementType())
        {
            entries.Add(viewEntry with { Title = GetImageName(doc, image), Kind = PdfSheetEntryKind.Figure });
        }
    }

    private static (double X, double Y) GetSheetOrigin(ViewSheet sheet)
    {
        using var titleBlocks = new FilteredElementCollector(sheet.Document, sheet.Id);
        Element? titleBlock = titleBlocks.OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().FirstElement();
        using BoundingBoxXYZ? bounds = titleBlock?.get_BoundingBox(sheet);
        if (bounds is not null)
        {
            XYZ min = bounds.Min;
            return (min.X, min.Y);
        }

        using BoundingBoxUV paper = sheet.Outline;
        return (paper.Min.U, paper.Min.V);
    }

    private static PdfSheetEntry CreateEntry(
        string title, PdfSheetEntryKind kind, Element element, ViewSheet sheet, (double X, double Y) origin)
    {
        using BoundingBoxXYZ? bounds = element.get_BoundingBox(sheet);
        return CreateEntry(title, kind, bounds?.Max, origin);
    }

    private static PdfSheetEntry CreateEntry(string title, PdfSheetEntryKind kind, XYZ? topRight, (double X, double Y) origin)
    {
        if (topRight is null)
        {
            return new PdfSheetEntry(title, kind, double.NegativeInfinity, double.NegativeInfinity);
        }

        double right = UnitManager.FootToMm(topRight.X - origin.X);
        double top = UnitManager.FootToMm(topRight.Y - origin.Y);
        return new PdfSheetEntry(title, kind, right, top);
    }

    private static string GetImageName(Document doc, Element image)
    {
        return doc.GetElement(image.GetTypeId())?.Name ?? image.Name;
    }
}
