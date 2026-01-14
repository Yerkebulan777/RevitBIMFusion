namespace SiteLayout.Models
{
    public class MassParameters
    {
        public double FirstFloorHeight { get; set; }
        public double TypicalFloorHeight { get; set; }
        public int TypicalFloorsCount { get; set; }

        public double TotalHeight => FirstFloorHeight + (TypicalFloorHeight * TypicalFloorsCount);
    }
}
