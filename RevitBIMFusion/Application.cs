using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands;
using RevitBIMFusion.Infrastructure;

namespace RevitBIMFusion
{
    [UsedImplicitly]
    public class Application : ExternalApplication
    {
        public override void OnStartup()
        {
            _ = AssemblyResolver.Instance;
            Host.Start();
            CreateRibbon();
        }

        public override void OnShutdown()
        {
            AssemblyResolver.Instance.Dispose();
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