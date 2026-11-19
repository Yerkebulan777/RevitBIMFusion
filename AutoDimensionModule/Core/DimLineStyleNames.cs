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
    public const string Extend = "10 DIM Extend";
    public const string SmallRoom = "09 DIM LineSelection";
    public const string Faces = "03 DIM Faces";
    public const string CrossMerge = "11 DIM CrossMerge";
    public const string References = "12 DIM References";
    public const string Planning = "13 DIM Placement";
    public const string Creation = "14 DIM Creation";
    public const string Text = "14 DIM Text";

    internal static readonly (DimStep Step, string Name)[] RenumberedLayers =
    [
        (DimStep.SmallRoom, "09 DIM SmallRoom"),
        (DimStep.SmallRoom, "10 DIM LineSelection"),
        (DimStep.Extend, "11 DIM Extend"),
        (DimStep.CrossMerge, "12 DIM CrossMerge"),
        (DimStep.Dimensions, "13 DIM References"),
        (DimStep.Planning, "14 DIM Placement"),
        (DimStep.Creation, "15 DIM Text"),
        (DimStep.Creation, "15 DIM Creation"),
    ];
}
