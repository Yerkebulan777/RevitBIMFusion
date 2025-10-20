namespace LintelMaster
{
    /// <summary>
    /// Grouping configuration
    /// </summary>
    public class GroupingConfig
    {
        #region Parameter Names
        /// <summary>
        /// Parameter name for wall thickness
        /// </summary>
        public required string ThickParameterName { get; set; } = "Толщина стены";

        /// <summary>
        /// Parameter name for opening width
        /// </summary>
        public required string WidthParameterName { get; set; } = "Ширина проема";

        /// <summary>
        /// Parameter name for height
        /// </summary>
        public required string HeightParameterName { get; set; } = "Высота";
        #endregion

        #region Grouping Weight Properties
        /// <summary>
        /// Weight for wall thickness (value from 0 to 1)
        /// </summary>
        public double ThickWeight { get; set; } = 0.6;

        /// <summary>
        /// Weight for opening width (value from 0 to 1)
        /// </summary>
        public double WidthWeight { get; set; } = 0.3;

        /// <summary>
        /// Weight for height (value from 0 to 1)
        /// </summary>
        public double HeightWeight { get; set; } = 0.1;

        /// <summary>
        /// Weight for group size factor (value from 0 to 1)
        /// </summary>
        public double GroupSizeWeight { get; set; } = 0.4;
        #endregion

        #region Grouping Tolerance Properties
        /// <summary>
        /// Tolerance for wall thickness (mm)
        /// </summary>
        public int ThickTolerance { get; set; } = 25;

        /// <summary>
        /// Tolerance for opening width (mm)
        /// </summary>
        public int WidthTolerance { get; set; } = 50;

        /// <summary>
        /// Tolerance for height (mm)
        /// </summary>
        public int HeightTolerance { get; set; } = 300;

        /// <summary>
        /// Maximum allowable deviation for merging groups (mm)
        /// </summary>
        public int MaxTotalDeviation { get; set; } = 500;
        #endregion

        #region Grouping Parameters
        /// <summary>
        /// Optimal target group size
        /// </summary>
        public int OptimalGroupSize { get; set; } = 10;

        #endregion

        #region Marking Parameters

        /// <summary>
        /// Prefix for marks
        /// </summary>
        public string Prefix { get; set; } = "ПР-";

        /// <summary>
        /// Parameter name for mark
        /// </summary>
        public string MarkParam { get; set; } = "BI_марка_изделия";

        #endregion

    }
}