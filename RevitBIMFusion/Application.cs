using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands;
using RevitBIMFusion.Infrastructure;

namespace RevitBIMFusion
{
    [UsedImplicitly]
    public class Application : ExternalApplication
    {
        private IDisposable? _assemblyResolver;

        public override void OnStartup()
        {
            _assemblyResolver = AssemblyResolver.Instance;

            AppHost.Start();
            CreateRibbon();
        }


        public override void OnShutdown()
        {
            _assemblyResolver?.Dispose();
            AppHost.Stop();
        }


        private void CreateRibbon()
        {
            RibbonPanel panel = Application.CreatePanel("Commands", "Fusion");

            panel.AddPushButton<ApartographyCommand>("Apartography")
                .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
                .SetToolTip("Analyze building apartments and rooms");
        }


    }
}