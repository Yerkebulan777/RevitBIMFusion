using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;

namespace RespectUI.Controls;

/// <summary>
///     Windows peer disabling automation. Removes freezes when using Tooltip, Popup
/// </summary>
/// <remarks>
///     
/// </remarks>
public sealed class NoAutomationWindowPeer(System.Windows.Window owner) : WindowAutomationPeer(owner)
{
    protected override List<AutomationPeer> GetChildrenCore()
    {
        return [];
    }
}


