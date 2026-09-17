namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelApply
{
    internal static LabelViewApplyResult Summarize(IReadOnlyList<LabelApplyComponentResult> components, bool abortTransaction)
    {
        int unresolved = 0;
        bool anyFailure = false;
        bool anyNotApplied = false;
        bool anyApplied = false;
        bool abort = abortTransaction;
        bool searchLimited = false;
        for (int i = 0; i < components.Count; i++)
        {
            LabelApplyComponentResult component = components[i];
            abort |= component.AbortGroup;
            searchLimited |= component.SearchStatus == LabelSolveStatus.TimeLimit;
            if (component.Status == LabelApplyStatus.ApplyFailure)
            {
                anyFailure = true;
                unresolved += component.UnresolvedTextKeys.Count;
            }
            else if (component.Status == LabelApplyStatus.NotApplied)
            {
                anyNotApplied = true;
                unresolved += component.UnresolvedTextKeys.Count;
            }
            else
            {
                anyApplied = true;
            }
        }

        if (abort)
        {
            return new LabelViewApplyResult(false, false, true, unresolved, "Раскладка отменена: не удалось записать TextPosition.", components);
        }

        if (anyFailure && anyApplied)
        {
            return new LabelViewApplyResult(false, true, false, unresolved, "Часть компонент применена.", components);
        }

        if (anyFailure)
        {
            return new LabelViewApplyResult(false, false, false, unresolved, "Не удалось применить раскладку размерного текста.", components);
        }

        if (components.Count == 0 || (anyApplied && !anyNotApplied))
        {
            return new LabelViewApplyResult(true, false, false, 0, string.Empty, components);
        }

        string message = searchLimited
            ? "Поиск раскладки остановился по лимиту времени или ресурсов. Отсутствие места не доказано."
            : $"Для {unresolved} размерных подписей не найдено допустимое размещение.";
        return new LabelViewApplyResult(false, true, false, unresolved, message, components);
    }
}
