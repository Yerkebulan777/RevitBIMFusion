namespace LevelAssignment
{
    internal record struct LevelContext
    {
        public int Index { get; set; }
        public int FloorNumber { get; set; }
        public string LevelName { get; set; }
        public int TotalLevelCount { get; set; }
        public double ElevationDelta { get; set; }
        public double DisplayElevation { get; set; }
        public double PreviousElevation { get; set; }
    }
}
