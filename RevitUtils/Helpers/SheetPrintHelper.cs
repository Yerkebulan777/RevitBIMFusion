using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using WinForms = System.Windows.Forms;

namespace RevitUtils.Helpers;

/// <summary>Печать листа в файл: подготовка листа и SubmitPrint.</summary>
public static class SheetPrintHelper
{
    private const int SettleCycles = 5;
    private const int SettleCycleDelayMs = 50;

    public static bool TryPrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null)
    {
        if (!RefreshAndPrepareSheet(uidoc, sheet, logger, out string? failureReason))
        {
            logger?.LogWarning("Sheet {SheetNumber}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }

        PrintManager printManager = uidoc.Document.PrintManager;

        // Revit SubmitPrint бросает "The files already exist!", если PrintToFileName уже на диске
        // (leftover от прошлого запуска / группы с тем же temp-именем). PDF24 overwrite тут не помогает.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        printManager.PrintToFileName = outputPath;

        if (printManager.SubmitPrint(sheet))
        {
            return true;
        }

        logger?.LogWarning("Sheet {SheetNumber}: SubmitPrint failed", sheet.SheetNumber);
        return false;
    }


    private static bool RefreshAndPrepareSheet(UIDocument uidoc, ViewSheet sheet, ILogger? logger, out string? failureReason)
    {
        failureReason = null;

        Document doc = uidoc.Document;

        ViewHelper.LogSheetViewportDiagnostics(sheet, logger);

        foreach (View view in ViewHelper.GetPrintableSheetViews(sheet))
        {
            if (!ViewHelper.ActivateAndRefresh(uidoc, view, logger))
            {
                failureReason = "viewport refresh failed";
                return false;
            }

            SettleUiBeforePrint();
        }

        if (!ViewHelper.OpenView(uidoc, sheet, logger))
        {
            failureReason = "sheet activate failed";
            return false;
        }

        SettleUiBeforePrint();

        if (!TitleBlockHelper.TryPrepareSheetLayout(doc, sheet, logger, out failureReason))
        {
            failureReason ??= "sheet layout failed";
            return false;
        }

        if (!TransactionHelper.CreateTransaction(doc, "Regenerate before print", doc.Regenerate, logger))
        {
            failureReason = "regenerate failed";
            return false;
        }

        if (TitleBlockHelper.TryGetTitleBlockBoundingBox(sheet, out BoundingBoxXYZ? titleBlockBox) &&
            titleBlockBox is not null)
        {
            if (!ViewHelper.TryZoomToRectangle(uidoc, sheet, titleBlockBox, logger))
            {
                failureReason = "title block zoom failed";
                return false;
            }
        }
        else if (!ViewHelper.TryZoomSheetNative(uidoc, sheet, logger))
        {
            failureReason = "sheet zoom failed";
            return false;
        }

        SettleUiBeforePrint();

        return true;
    }

    // WHY: ActiveView/RefreshActiveView/Zoom применяются асинхронно через очередь сообщений
    // UI-потока, а SubmitPrint фиксирует состояние «как есть» — чистый Sleep очередь не
    // обрабатывает, и Revit не может доделать работу, пока поток занят.
    private static void SettleUiBeforePrint()
    {
        for (int i = 0; i < SettleCycles; i++)
        {
            WinForms.Application.DoEvents();
            Thread.Sleep(SettleCycleDelayMs);
        }
    }
}
