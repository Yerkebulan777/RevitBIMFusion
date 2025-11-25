using ApartmentCalculator;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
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

            Host.Start();
            CreateRibbon();
        }

        public override void OnShutdown()
        {
            _assemblyResolver?.Dispose();

            Host.Stop();
        }

        private void CreateRibbon()
        {
            RibbonPanel panel = Application.CreatePanel("Commands", "RevitBIMFusion");

            //_ = panel.AddPushButton<ApartmentographyCommand>("RunHybridWallCheck")
            //    .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            //    .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
        }


    }
}