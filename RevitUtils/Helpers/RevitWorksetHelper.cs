using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.RegularExpressions;
using View = Autodesk.Revit.DB.View;


namespace RevitUtils.Helpers
{
    internal static class RevitWorksetHelper
    {
        public static void SetWorksetsToVisible(Document doc, View view, ILogger? logger = null)
        {
            if (doc.IsWorkshared)
            {
                using Transaction trx = new(doc);
                TransactionStatus status = trx.Start("SetWorksetsToVisible");
                IList<Workset> worksets = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets();
                WorksetDefaultVisibilitySettings defaultVisibility = WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc);

                try
                {
                    if (status == TransactionStatus.Started)
                    {
                        foreach (Workset workset in worksets)
                        {
                            if (workset.IsEditable)
                            {
                                WorksetId wid = new(workset.Id.IntegerValue);

                                if (!defaultVisibility.IsWorksetVisible(wid))
                                {
                                    defaultVisibility.SetWorksetVisibility(wid, true);
                                }

                                if (view.GetWorksetVisibility(wid) == WorksetVisibility.Hidden)
                                {
                                    view.SetWorksetVisibility(wid, WorksetVisibility.Visible);
                                }

                            }
                        }

                        status = trx.Commit();
                    }
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to set worksets to visible in view {ViewName}", view.Name);
                }
                finally
                {
                    logger?.LogDebug("Set worksets to visible for view {ViewName}", view.Name);

                    if (!trx.HasEnded())
                    {
                        _ = trx.RollBack();
                    }
                }
            }
        }


        public static void HideWorksetsByPattern(Document doc, View view, string pattern, ILogger? logger = null)
        {
            IList<Workset> worksetList = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets();
            worksetList = worksetList.Where(w => Regex.IsMatch(w.Name, pattern, RegexOptions.IgnoreCase)).ToList();

            if (worksetList.Count > 0)
            {
                StringBuilder builder = new();

                using Transaction trans = new(doc);

                TransactionStatus status = trans.Start($"HideWorkset{pattern}");

                _ = builder.AppendLine($"Start hide worksets by {pattern}");

                if (status == TransactionStatus.Started)
                {
                    foreach (Workset workset in worksetList)
                    {
                        using SubTransaction subTrans = new(doc);

                        try
                        {
                            status = subTrans.Start();

                            WorksetId wid = new(workset.Id.IntegerValue);

                            _ = builder.AppendLine("PrinterName: " + workset.Name);
                            _ = builder.AppendLine("Kind: " + workset.Kind);
                            _ = builder.AppendLine("Is open: " + workset.IsOpen);
                            _ = builder.AppendLine("UniqueId: " + workset.UniqueId);
                            _ = builder.AppendLine("Is editable: " + workset.IsEditable);
                            _ = builder.AppendLine("Is default: " + workset.IsDefaultWorkset);
                            _ = builder.AppendLine("Is visible: " + workset.IsVisibleByDefault);

                            if (view.GetWorksetVisibility(wid) == WorksetVisibility.Visible)
                            {
                                view.SetWorksetVisibility(wid, WorksetVisibility.Hidden);
                            }

                            status = subTrans.Commit();
                        }
                        catch (Exception ex)
                        {
                            _ = builder.AppendLine(ex.Message);
                            status = subTrans.RollBack();
                        }
                        finally
                        {
                            logger?.LogDebug("Workset hide operation: {Info}", builder.ToString());
                        }
                    }

                    status = trans.Commit();
                }
            }
        }



    }
}
