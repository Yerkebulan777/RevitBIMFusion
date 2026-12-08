using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Ui;

/// <summary>
///     Fluent helpers over the raw Revit ribbon API: the in-repo replacement for the
///     Nice3point.Revit.Extensions.UI members used by <see cref="RibbonPanelBuilder" />.
/// </summary>
internal static class RibbonExtensions
{
    /// <summary>Creates a panel in the named tab; the tab itself is created on first run.</summary>
    public static RibbonPanel CreatePanel(this UIControlledApplication application, string panelName, string tabName)
    {
        try
        {
            application.CreateRibbonTab(tabName);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // The tab already exists; Revit has no public API to ask beforehand.
        }

        return application.CreateRibbonPanel(tabName, panelName);
    }

    public static PulldownButton AddPullDownButton(this RibbonPanel panel, string internalName, string buttonText)
    {
        return (PulldownButton)panel.AddItem(new PulldownButtonData(internalName, buttonText));
    }

    public static PushButton AddPushButton(this RibbonPanel panel, Type command, string buttonText)
    {
        return (PushButton)panel.AddItem(CreateButtonData(command, buttonText));
    }

    public static PushButton AddPushButton(this PulldownButton pullDownButton, Type command, string buttonText)
    {
        return pullDownButton.AddPushButton(CreateButtonData(command, buttonText));
    }

    /// <summary>Sets the availability controller; it must share the assembly with the external command.</summary>
    public static PushButton SetAvailabilityController<T>(this PushButton button) where T : IExternalCommandAvailability, new()
    {
        button.AvailabilityClassName = typeof(T).FullName;
        return button;
    }

    public static TItem SetToolTip<TItem>(this TItem item, string toolTip) where TItem : RibbonItem
    {
        item.ToolTip = toolTip;
        return item;
    }

    public static TButton SetLargeImage<TButton>(this TButton button, string imageUri) where TButton : RibbonButton
    {
        button.LargeImage = new BitmapImage(new Uri(imageUri, UriKind.RelativeOrAbsolute));
        return button;
    }

    private static PushButtonData CreateButtonData(Type command, string buttonText)
    {
        return new PushButtonData(command.FullName, buttonText, command.Assembly.Location, command.FullName);
    }
}
