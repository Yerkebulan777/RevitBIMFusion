namespace FamilyAutoValidator.Core;

/// <summary>Причина ошибки валидации: сколько типоразмеров и семейств её имеют.</summary>
public sealed record FmCauseCount(string Reason, int FamilyCount, int TypeSizeCount);
