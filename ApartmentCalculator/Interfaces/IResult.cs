namespace ApartmentCalculator.Interfaces
{
    /// <summary>
    /// Интерфейс для результата операции с безопасной обработкой ошибок
    /// </summary>
    public interface IResult<T>
    {
        /// <summary>
        /// Успешна ли операция
        /// </summary>
        bool IsSuccess { get; }

        /// <summary>
        /// Значение результата (только если IsSuccess == true)
        /// </summary>
        T? Value { get; }

        /// <summary>
        /// Сообщение об ошибке (только если IsSuccess == false)
        /// </summary>
        string? Error { get; }

        /// <summary>
        /// Выполнить действие в зависимости от результата
        /// </summary>
        void Match(Action<T> onSuccess, Action<string> onError);
    }
}