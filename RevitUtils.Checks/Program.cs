using RevitUtils.Failures;

DialogButtonInfo preferred = new((IntPtr)1, 1001, "Continue", true, true);
DialogButtonInfo defaultButton = new((IntPtr)2, 1002, "Cancel", true, true);

Assert(RevitDialogMonitor.GetPreferredControlId("TaskDialog_Missing_Third_Party_Updater") == 1001,
    "Missing updater dialog must continue with control ID 1001.");
Assert(RevitDialogMonitor.GetPreferredControlId("TaskDialog_Location_Position_Changed") == 1002,
    "Location dialog must use control ID 1002.");
Assert(RevitDialogMonitor.GetPreferredControlId("Dialog_Revit_DocWarnDialog") is null,
    "Document warning must use its real default button.");
Assert(RevitDialogMonitor.SelectButton([preferred, defaultButton], 1001, 1002)?.ControlId == 1001,
    "Preferred control ID must win.");
Assert(RevitDialogMonitor.SelectButton([preferred, defaultButton], null, 1002)?.ControlId == 1002,
    "Default control ID must win.");
Assert(RevitDialogMonitor.SelectButton([preferred], null, null)?.ControlId == 1001,
    "A single enabled button must be selected.");
Assert(RevitDialogMonitor.SelectButton(
        [
            new DialogButtonInfo((IntPtr)3, 1003, "Alpha", true, true),
            new DialogButtonInfo((IntPtr)4, 1004, "Beta", true, true),
        ], null, null) is null,
    "An ambiguous unknown set must not be guessed.");
Assert(RevitDialogMonitor.SelectButton(
        [new DialogButtonInfo((IntPtr)5, 1, "&Ok", true, true), defaultButton], null, null)?.ControlId == 1,
    "Known button text must ignore ampersands and case.");

Console.WriteLine("Revit dialog checks passed.");

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
