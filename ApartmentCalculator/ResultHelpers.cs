using ApartmentCalculator.Interfaces;

namespace ApartmentCalculator
{
    /// <summary>
    /// Реализация паттерна Result для безопасной обработки операций
    /// </summary>
    public class OperationResult<T>(bool isSuccess, T? value, string? error) : IResult<T>
    {
        private readonly T? _value = value;
        private readonly string? _error = error;

        public bool IsSuccess { get; } = isSuccess;
        public T? Value => IsSuccess ? _value : throw new InvalidOperationException("Нельзя получить Value из неуспешного результата");
        public string? Error => IsSuccess ? null : _error ?? "Неизвестная ошибка";

        public void Match(Action<T> onSuccess, Action<string> onError)
        {
            if (IsSuccess)
                onSuccess(_value!);
            else
                onError(_error!);
        }

        public override string ToString()
        {
            return IsSuccess
                ? $"Success: {(_value?.ToString() ?? "null")}"
                : $"Failure: {_error}";
        }
    }

    /// <summary>
    /// Вспомогательный класс для создания результатов операций
    /// </summary>
    public static class ResultHelpers
    {
        /// <summary>
        /// Создать успешный результат
        /// </summary>
        public static IResult<T> Success<T>(T value) => new OperationResult<T>(true, value, null);

        /// <summary>
        /// Создать результат с ошибкой
        /// </summary>
        public static IResult<T> Failure<T>(string error) => new OperationResult<T>(false, default, error);

        /// <summary>
        /// Создать результат с ошибкой из исключения
        /// </summary>
        public static IResult<T> Failure<T>(Exception ex, string? customMessage = null) =>
            new OperationResult<T>(false, default, customMessage ?? ex.Message);

        /// <summary>
        /// Асинхронно выполнить функцию и обернуть результат
        /// </summary>
        public static async Task<IResult<T>> TryAsync<T>(Func<Task<T>> func, string? errorMessage = null)
        {
            try
            {
                var value = await func();
                return Success(value);
            }
            catch (Exception ex)
            {
                return Failure<T>(ex, errorMessage);
            }
        }

        /// <summary>
        /// Синхронно выполнить функцию и обернуть результат
        /// </summary>
        public static IResult<T> Try<T>(Func<T> func, string? errorMessage = null)
        {
            try
            {
                var value = func();
                return Success(value);
            }
            catch (Exception ex)
            {
                return Failure<T>(ex, errorMessage);
            }
        }
    }
}