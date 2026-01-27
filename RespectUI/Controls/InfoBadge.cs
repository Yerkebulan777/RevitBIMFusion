namespace RespectUI.Controls;

public class InfoBadge : System.Windows.Controls.ContentControl
{
    static InfoBadge()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(InfoBadge),
            new FrameworkPropertyMetadata(typeof(InfoBadge))
        );
    }
}
