namespace AutoDimensionModule.Settings;

// Revit line-style names of the stage layers; strings are persisted in documents. Revit-free so the stage table and its tests can use them.
public static partial class DimLineStyles
{
    public const string Contour = "01 DIM Contour";
    public const string Perim = "02 DIM Perim";
    public const string Rooms = "04 DIM Rooms";
    public const string Extend = "05 DIM Extend";
    public const string SmallRoom = "06 DIM LineSelection";
    public const string Faces = "03 DIM Faces";
    public const string CrossMerge = "07 DIM CrossMerge";
    public const string References = "08 DIM References";
    public const string Planning = "09 DIM Placement";
    public const string Text = "10 DIM Text";

    internal static readonly (DimStep Step, string Name)[] RenumberedLayers =
    [
        (DimStep.SmallRoom, "05 DIM LineSelection"),
        (DimStep.Extend, "06 DIM Extend"),
        (DimStep.Rooms, "04 DIM Finish"),
        (DimStep.Rooms, "05 DIM CornerJoin"),
        (DimStep.Rooms, "06 DIM Weight"),
        (DimStep.Rooms, "07 DIM Offset"),
        (DimStep.Rooms, "08 DIM RoomMerge"),
        (DimStep.SmallRoom, "09 DIM LineSelection"),
        (DimStep.Extend, "10 DIM Extend"),
        (DimStep.CrossMerge, "11 DIM CrossMerge"),
        (DimStep.Dimensions, "12 DIM References"),
        (DimStep.Planning, "13 DIM Placement"),
        (DimStep.Creation, "14 DIM Text"),
        (DimStep.Creation, "14 DIM Creation"),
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
