using System.Windows;
using System.Windows.Automation.Peers;

namespace RespectUI.Controls.Automation;

/// <summary>
///     Windows peer disabling automation. Removes freezes when using Tooltip, Popup
/// </summary>
/// <remarks>
///     
/// </remarks>
public sealed class NoAutomationWindowPeer(Window owner) : WindowAutomationPeer(owner)
{
    protected override List<AutomationPeer> GetChildrenCore()
    {
        return [];
    }
}


