namespace AutoDimensionModule.Core;

// Revit line-style names of the stage layers; strings are persisted in documents. Revit-free so the stage table and its tests can use them.
public static partial class DimLineStyles
{
    public const string Contour = "01 DIM Contour";
    public const string Perim = "02 DIM Perim";
    public const string Finish = "04 DIM Finish";
    public const string CornerJoin = "05 DIM CornerJoin";
    public const string Weight = "06 DIM Weight";
    public const string Offset = "07 DIM Offset";
    public const string RoomMerge = "08 DIM RoomMerge";
    public const string Extend = "11 DIM Extend";
    public const string SmallRoom = "09 DIM SmallRoom";
    public const string Faces = "03 DIM Faces";
    public const string DupRef = "10 DIM LineSelection";
    public const string CrossMerge = "12 DIM CrossMerge";
    public const string References = "13 DIM References";
    public const string SharedMerge = "14 DIM SharedMerge";
    public const string ShortMerge = SharedMerge;
    public const string Planning = "15 DIM Placement";
    public const string Creation = "16 DIM Creation";
    public const string Text = "16 DIM Text";
}
