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

    /// <summary>Название проекта BI Design начинается с шифра, за которым не идёт цифра («3240 ЖК…» — да, «32401…» — нет).</summary>
    public static bool NameStartsWithCode(string? projectName, int code)
    {
        string prefix = code.ToString();
        return projectName is not null
            && projectName.StartsWith(prefix, StringComparison.Ordinal)
            && (projectName.Length == prefix.Length || !char.IsDigit(projectName[prefix.Length]));
    }

    /// <summary>Что не так с выбором проекта по шифру; null — совпал ровно один.</summary>
    public static string? DescribeMatchProblem(int code, IReadOnlyList<FmProject> matches) => matches.Count switch
    {
        0 => $"Проект с шифром {code} не найден в BI Design: проверка выполнена без проекта.",
        1 => null,
        _ => $"Шифру {code} соответствуют несколько проектов ({string.Join(", ", matches.Select(match => match.ProjectName))}): взят первый.",
    };
}
