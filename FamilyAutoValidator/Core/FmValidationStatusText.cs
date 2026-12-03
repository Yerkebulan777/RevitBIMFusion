namespace FamilyAutoValidator.Core;

/// <summary>Единый источник текстов статусов и правила «ошибка или нет» (порт WebCheckerModel.EnumToString / IsStatusError).</summary>
public static class FmValidationStatusText
{
    public static string GetText(int status) => status switch
    {
        0 => "Семейство не зарегистрировано",
        1 => "Семейство зарегистрировано, но не актуально",
        2 => "Семейство зарегистрировано, но устаревшее",
        3 => "Семейство зарегистрировано, но имена не совпадают",
        4 => "Семейство зарегистрировано и валидно",
        5 => "Изменены значения параметров",
        6 => "Типоразмер не зарегистрирован в базе",
        7 => "Имя типоразмера изменено",
        8 => "Изменена геометрия типа",
        9 => "Семейство зарегистрировано, но устаревшее",
        10 => "Типоразмер зарегистрирован в базе",
        11 => "Семейства и типоразмер не действительны",
        12 => "Типоразмер удален",
        13 => "Обязательный параметр удален",
        14 => "Игнорирован",
        15 => "Типоразмер устарело",
        16 => "Семейство устарело",
        _ => "",
    };

    public static bool IsError(int status, int? mustUpdateStatus) => status switch
    {
        (int)FmValidationStatus.RegisteredAndRelevant => false,
        (int)FmValidationStatus.TypeSizeRegistered => false,
        (int)FmValidationStatus.Ignored => false,
        (int)FmValidationStatus.ChangedTypeSizeVersion => mustUpdateStatus == 1,
        _ => true,
    };
}
