using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitUtils.Helpers;

/// <summary>The open view windows of a document; every <see cref="UIView"/> handle is released on dispose.</summary>
public sealed class OpenViewWindows(UIDocument uiDocument) : IDisposable
{
    public IList<UIView> All { get; } = uiDocument.GetOpenUIViews();

    /// <summary>The window of the view, or <see langword="null"/> when the view is not open.</summary>
    public UIView? Find(ElementId viewId) => All.FirstOrDefault(window => window.ViewId == viewId);

    public void Dispose()
    {
        foreach (UIView window in All)
        {
            window.Dispose();
        }
    }
}
