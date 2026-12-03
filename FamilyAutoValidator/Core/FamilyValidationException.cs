namespace FamilyAutoValidator.Core;

/// <summary>Ошибка валидации с готовым текстом для пользователя (сервер, проект, ПЧ, файл).</summary>
public sealed class FamilyValidationException : Exception
{
    public FamilyValidationException()
    {
    }

    public FamilyValidationException(string message) : base(message)
    {
    }

    public FamilyValidationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
