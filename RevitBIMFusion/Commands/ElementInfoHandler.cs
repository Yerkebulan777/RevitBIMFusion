using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ElementInfoModule.Core;
using ElementInfoModule.Services;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Windows;

namespace RevitBIMFusion.Commands;

/// <summary>Категория, тип, Id и основные параметры выбранных элементов — в буфер обмена.</summary>
public sealed class ElementInfoHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        if (uidoc is null)
        {
            message = "ActiveUIDocument: null.";
            return Result.Failed;
        }

        ICollection<ElementId> ids = uidoc.Selection.GetElementIds();
        if (ids.Count == 0)
        {
            try
            {
                IList<Reference> picked = uidoc.Selection.PickObjects(
                    Autodesk.Revit.UI.Selection.ObjectType.Element,
                    "Выберите элементы и нажмите «Готово».");
                var pickedIds = new List<ElementId>(picked.Count);
                foreach (Reference reference in picked)
                {
                    pickedIds.Add(reference.ElementId);
                }

                ids = pickedIds;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                message = "";
                return Result.Cancelled;
            }
        }

        IReadOnlyList<ElementInfoRecord> records = ElementInfoReader.Read(uidoc.Document, ids);
        if (records.Count == 0)
        {
            message = "Нет геометрических элементов.";
            return Result.Failed;
        }

        string text = ElementInfoText.Format(records);
        try
        {
            Clipboard.SetDataObject(text, true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            message = ex.Message;
            return Result.Failed;
        }

        message = "";
        TaskDialog.Show("INFO", ElementInfoText.Summary(records));
        return Result.Succeeded;
    }
}
