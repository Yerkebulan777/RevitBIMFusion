using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Core;

/// <summary>Контекст образмеривания: общие данные, вычисленные один раз на весь запуск.</summary>
internal sealed record ColumnDimensionContext(
    Document Doc,
    View View,
    IList<Grid> Grids,
    Options GeometryOptions,
    ElementId MeasureTextTypeId,
    int ViewScale);
