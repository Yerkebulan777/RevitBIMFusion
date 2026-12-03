namespace FamilyAutoValidator.Core;

/// <summary>Результат сбора: семейства и системные типоразмеры модели плюс все пользовательские семейства (all_families).</summary>
public sealed record FmCollectedFamilies(IReadOnlyList<FmFamilyEntry> Entries, IReadOnlyList<string> AllFamilies);
