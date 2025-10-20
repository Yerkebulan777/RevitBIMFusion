using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands;

namespace RevitBIMFusion
{
    /// <summary>
    ///     Application entry point
    /// </summary>
    [UsedImplicitly]
    public class Application : ExternalApplication
    {
        public override void OnStartup()
        {
            Host.Start();
            CreateRibbon();
        }

        public override void OnShutdown()
        {
            Host.Stop();
        }

        private void CreateRibbon()
        {
            Autodesk.Revit.UI.RibbonPanel panel = Application.CreatePanel("Commands", "RevitBIMFusion");

            panel.AddPushButton<StartupCommand>("Execute")
                .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
        }
    }
}