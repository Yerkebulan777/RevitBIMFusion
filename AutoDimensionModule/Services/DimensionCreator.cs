using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Адаптер создания размера: <see cref="PlanLineDimensioner.TryCreate"/> + сдвиг переполненного
/// текста через замороженный <see cref="DimensionTextShiftHelper"/> (измеритель ширины текста —
/// <see cref="DimensionTextWidthMeasurer"/>).
/// </summary>
internal sealed class DimensionCreator
{
    private readonly View _view;
    private readonly DimensionTextWidthMeasurer _measurer;
    private readonly ILogger? _logger;

    internal DimensionCreator(View view, DimensionTextWidthMeasurer measurer, ILogger? logger)
    {
        _view = view;
        _measurer = measurer;
        _logger = logger;
    }

    public Dimension? Place(Line line, IReadOnlyList<long> ids, DimensionType type, XYZ direction, DimensionTextShiftSizing sizing)
    {
        Dimension? dimension = PlanLineDimensioner.TryCreate(_view, line, ids, type, _logger);
        if (dimension is not null)
        {
            DimensionTextShiftHelper.ShiftOverflowingEndTexts(
                dimension,
                valueString => _measurer.MeasureWidth(valueString, sizing),
                extraGapModelFt: 0,
                preferredAlong: direction,
                logger: _logger);
        }

        return dimension;
    }
}
