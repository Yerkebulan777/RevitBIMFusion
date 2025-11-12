namespace ApartmentCalculator.Interfaces
{
    /// <summary>
    /// Интерфейс для паттерна Result, который позволяет безопасно обрабатывать результаты операций
    /// </summary>
    /// <typeparam name="T">Тип значения результата</typeparam>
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
        /// <param name="onSuccess">Действие при успехе</param>
        /// <param name="onError">Действие при ошибке</param>
        void Match(Action<T> onSuccess, Action<string> onError);

        /// <summary>
        /// Преобразовать значение
        /// </summary>
        /// <typeparam name="TResult">Тип нового значения</typeparam>
        /// <param name="mapper">Функция преобразования</param>
        /// <returns>Новый результат с преобразованным значением</returns>
        IResult<TResult> Map<TResult>(Func<T, TResult> mapper);

        /// <summary>
        /// Выполнить действие только при успехе
        /// </summary>
        /// <param name="action">Действие для выполнения</param>
        /// <returns>Этот же результат для цепочки вызовов</returns>
        IResult<T> OnSuccess(Action<T> action);

        /// <summary>
        /// Выполнить действие только при ошибке
        /// </summary>
        /// <param name="action">Действие для выполнения</param>
        /// <returns>Этот же результат для цепочки вызовов</returns>
        IResult<T> OnError(Action<string> action);
    }

    /// <summary>
    /// Интерфейс для фабрики результатов
    /// </summary>
    public interface IResultFactory
    {
        /// <summary>
        /// Создать успешный результат
        /// </summary>
        /// <typeparam name="T">Тип значения</typeparam>
        /// <param name="value">Значение</param>
        /// <returns>Успешный результат</returns>
        IResult<T> Success<T>(T value);

        /// <summary>
        /// Создать результат с ошибкой
        /// </summary>
        /// <typeparam name="T">Тип значения</typeparam>
        /// <param name="error">Сообщение об ошибке</param>
        /// <returns>Результат с ошибкой</returns>
        IResult<T> Failure<T>(string error);
    }
}