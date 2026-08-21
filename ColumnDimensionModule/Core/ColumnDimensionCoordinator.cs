using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ColumnDimensionModule.Models;
using ColumnDimensionModule.Services;
using ColumnDimensionModule.Ui;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ColumnDimensionModule.Core;

/// <summary>Оркестратор команды «Образмерить колонны»: проверка вида, диалог, сбор колонн, транзакции.</summary>
public sealed class ColumnDimensionCoordinator(ILogger logger)
{
    private const string MeasureTextTypeName = "tmpTT";

    /// <summary>Выполняет образмеривание колонн на активном виде плана.</summary>
    public ColumnDimensionResult Execute(UIDocument uidoc)
    {
        Document doc = uidoc.Document;
        View? view = doc.ActiveView;

        if (view is null)
        {
            return ColumnDimensionResult.Failure("Нет активного вида.");
        }

        if (view.ViewType is not (ViewType.FloorPlan or ViewType.EngineeringPlan))
        {
            return ColumnDimensionResult.Failure("Перед запуском плагина откройте «План этажа» или «План несущих конструкций».");
        }

        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);
        if (dimensionTypes.Count == 0)
        {
            return ColumnDimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        ColumnDimensionSettings settings = ColumnDimensionSettingsStore.Load(logger);
        var dialog = new ColumnDimensionDialog(dimensionTypes, settings, logger);
        if (dialog.ShowDialog() != true || dialog.Options is null)
        {
            return ColumnDimensionResult.Cancelled();
        }

        ColumnDimensionOptions options = dialog.Options;
        ColumnDimensionSettingsStore.Save(ColumnDimensionSettings.FromOptions(options), logger);

        List<FamilyInstance>? columns = ColumnSelectionService.CollectColumns(doc, uidoc.Selection, options.DimensionVisibleInView, logger);
        if (columns is null)
        {
            return ColumnDimensionResult.Cancelled();
        }

        if (columns.Count == 0)
        {
            return ColumnDimensionResult.Failure("Не выбрано ни одной колонны!");
        }

        int dimensioned = RunDimensioning(doc, view, columns, options);
        logger.LogInformation("Образмерено колонн: {Count} из {Total}", dimensioned, columns.Count);

        return ColumnDimensionResult.Success();
    }

    private int RunDimensioning(Document doc, View view, List<FamilyInstance> columns, ColumnDimensionOptions options)
    {
        TextMeasureService.ClearCache();
        using TransactionGroup group = new(doc, "Образмерить колонны");
        if (group.Start() != TransactionStatus.Started)
        {
            logger.LogWarning("Не удалось начать группу транзакций");
            return 0;
        }

        int dimensioned = 0;

        try
        {
            ElementId measureTextTypeId = CreateMeasureTextType(doc, options.DimensionType);

            var geometryOptions = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false,
                View = view,
            };

            var grids = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_Grids)
                .Cast<Grid>()
                .ToList();

            var context = new ColumnDimensionContext(doc, view, grids, geometryOptions, measureTextTypeId, ResolveViewScale(view));
            logger.LogInformation(
                "Образмеривание: масштаб вида {ViewScale}, тип размера {DimensionTypeId}, тип текста для замера {MeasureTextTypeId}",
                context.ViewScale, options.DimensionType.Id, context.MeasureTextTypeId);

            foreach (FamilyInstance column in columns)
            {
                try
                {
                    ColumnDimensionService.DimensionColumn(column, options, context, logger);
                    dimensioned++;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    logger.LogWarning("Колонна {Id} пропущена: {Message}", column.Id, ex.Message);
                }
            }

            DeleteMeasureTextType(doc, measureTextTypeId);
            _ = group.Assimilate();
        }
        finally
        {
            TextMeasureService.ClearCache();
            if (!group.HasEnded())
            {
                _ = group.RollBack();
            }
        }

        return dimensioned;
    }

    private static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => new FilteredElementCollector(doc)
            .OfClass(typeof(DimensionType))
            .Cast<DimensionType>()
            .Where(type => type.StyleType == DimensionStyleType.Linear)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, new AlphanumComparatorFastString())
            .ToList();

    /// <summary>Создаёт (или находит ранее оставленный) временный тип текста под замер ширины, повторяя оформление размера.</summary>
    private ElementId CreateMeasureTextType(Document doc, DimensionType dimensionType)
    {
        ElementId? result = null;

        _ = TransactionHelper.CreateTransaction(doc, "Создать временный тип текста под размер", () =>
        {
            TextNoteType? measureType = new FilteredElementCollector(doc)
                .OfClass(typeof(TextNoteType))
                .WhereElementIsElementType()
                .Cast<TextNoteType>()
                .FirstOrDefault(type => type.Name == MeasureTextTypeName);

            if (measureType is null)
            {
                if (new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).FirstElement() is not TextNoteType baseType)
                {
                    throw new InvalidOperationException("В документе нет ни одного типа текста.");
                }

                measureType = baseType.Duplicate(MeasureTextTypeName) as TextNoteType;
                CopyTextAppearance(measureType!, dimensionType);
            }

            result = measureType!.Id;
        }, logger);

        return result ?? throw new InvalidOperationException("Не удалось создать временный тип текста под размер.");
    }

    private static void CopyTextAppearance(TextNoteType target, DimensionType source)
    {
        CopyParameter(target, source, BuiltInParameter.TEXT_FONT);
        CopyParameter(target, source, BuiltInParameter.TEXT_SIZE);
        CopyParameter(target, source, BuiltInParameter.TEXT_STYLE_BOLD);
        CopyParameter(target, source, BuiltInParameter.TEXT_STYLE_ITALIC);
        CopyParameter(target, source, BuiltInParameter.TEXT_STYLE_UNDERLINE);
        CopyParameter(target, source, BuiltInParameter.TEXT_WIDTH_SCALE);
    }

    private static void CopyParameter(Element target, Element source, BuiltInParameter builtInParameter)
    {
        Parameter sourceParameter = source.get_Parameter(builtInParameter);
        Parameter targetParameter = target.get_Parameter(builtInParameter);

        if (sourceParameter is null || targetParameter is null || targetParameter.IsReadOnly)
        {
            return;
        }

        switch (sourceParameter.StorageType)
        {
            case StorageType.String:
                if (sourceParameter.AsString() is not null)
                {
                    _ = targetParameter.Set(sourceParameter.AsString()!);
                }

                break;
            case StorageType.Double:
                _ = targetParameter.Set(sourceParameter.AsDouble());
                break;
            case StorageType.Integer:
                _ = targetParameter.Set(sourceParameter.AsInteger());
                break;
        }
    }

    private void DeleteMeasureTextType(Document doc, ElementId measureTextTypeId)
    {
        _ = TransactionHelper.CreateTransaction(doc, "Удалить временный тип текста", () =>
        {
            if (measureTextTypeId != ElementId.InvalidElementId)
            {
                _ = doc.Delete(measureTextTypeId);
            }
        }, logger);
    }

    private static int ResolveViewScale(View view)
        => view.get_Parameter(BuiltInParameter.VIEW_SCALE_PULLDOWN_METRIC)?.AsInteger() ?? view.Scale;
}
