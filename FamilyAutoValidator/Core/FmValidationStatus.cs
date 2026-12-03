namespace FamilyAutoValidator.Core;

/// <summary>Статусы валидации Family Manager (номера сервера, плагин 1.0.0.15).</summary>
public enum FmValidationStatus
{
    NotRegistered = 0,
    RegisteredAndIrrelevant = 1,
    RegisteredAndOutdated = 2,
    RegisteredWithoutNameCoincidence = 3,
    RegisteredAndRelevant = 4,
    ChangedValueParameters = 5,
    TypeSizeNotRegistered = 6,
    ChangedTypeSizeName = 7,
    ChangedTypeSizeGeometry = 8,
    ChangedTypeSizeVersion = 9,
    TypeSizeRegistered = 10,
    CaseAndTypeSizeNotActive = 11,
    TypeSizeDeleted = 12,
    RequiredParameterDeleted = 13,
    Ignored = 14,
    TypeSizeOutdated = 15,
    CaseOutdated = 16,
}
