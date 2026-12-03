namespace FamilyAutoValidator.Core;

/// <summary>Шифр проекта из имени файла по ИТЗ: первая секция до «_» (то же условие, что в Command_CheckProject).</summary>
public static class ProjectCodeResolver
{
    public static bool TryParseCode(string? title, out int code)
    {
        code = 0;
        if (title is null or "")
        {
            return false;
        }

        string[] parts = title.Split('_');
        return parts.Length >= 4 && int.TryParse(parts[0], out code);
    }
}
