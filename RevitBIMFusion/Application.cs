using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Commands;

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
            RibbonPanel panel = Application.CreatePanel("Commands", "RevitBIMFusion");

            panel.AddPushButton<StartupCommand>("Execute")
                .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
        }



    }
}