namespace AutoDimensionModule.Core;

internal readonly record struct DimensionVisibility
{
    private readonly DimStep _step;

    internal DimensionVisibility(DimStep step, bool debugEnabled = false, bool shown = false)
    {
        _step = step;
        DebugEnabled = debugEnabled;
        CanShow = DimensionAlgorithmSettings.CanShowLayer(step, debugEnabled);
        Shown = shown && CanShow;
    }

    internal bool DebugEnabled { get; }

    internal bool Shown { get; }

    internal bool CanShow { get; }

    internal DimensionVisibility WithDebug(bool enabled) => new(_step, enabled, Shown);

    internal DimensionVisibility WithShown(bool shown) => new(_step, DebugEnabled, shown);

    internal static (bool CanShow, bool Rooms, bool Dimensions) Categories(IEnumerable<bool> debugFlags, bool rooms, bool dimensions)
    {
        bool canShow = DimensionAlgorithmSettings.AnyDebug(debugFlags);
        return (canShow, rooms && canShow, dimensions && canShow);
    }
}
