using ApartmentCalculator.Interfaces;

namespace ApartmentCalculator
{
    /// <summary>
    /// Вспомогательный класс для создания и работы с результатами операций
    /// </summary>
    public static class ResultHelpers
    {
        /// <summary>
        /// Реализация паттерна Result для безопасной обработки операций
        /// </summary>
        private sealed record OperationResult<T>(bool IsSuccess, T? Value, string? Error) : IResult<T>
        {
            public T? Value => IsSuccess ? Value : throw new InvalidOperationException("Нельзя получить Value из неуспешного результата");
            
            string? IResult<T>.Error => IsSuccess ? null : Error ?? "Неизвестная ошибка";

            public void Match(Action<T> onSuccess, Action<string> onError)
            {
                if (IsSuccess)
                {
                    onSuccess(Value!);
                }
                else
                {
                    onError(Error!);
                }
            }

            public override string ToString()
            {
                return IsSuccess
                    ? $"Success: {Value?.ToString() ?? "null"}"
                    : $"Failure: {Error}";
            }
        }

        /// <summary>
        /// Создать успешный результат
        /// </summary>
        public static IResult<T> Success<T>(T value)
        {
            return new OperationResult<T>(true, value, null);
        }

        /// <summary>
        /// Создать результат с ошибкой
        /// </summary>
        public static IResult<T> Failure<T>(string error)
        {
            return new OperationResult<T>(false, default, error);
        }

        /// <summary>
        /// Создать результат с ошибкой из исключения
        /// </summary>
        public static IResult<T> Failure<T>(Exception ex, string? customMessage = null)
        {
            return new OperationResult<T>(false, default, customMessage ?? ex.Message);
        }

        /// <summary>
        /// Асинхронно выполнить функцию и обернуть результат
        /// </summary>
        public static async Task<IResult<T>> TryAsync<T>(Func<Task<T>> func, string? errorMessage = null)
        {
            try
            {
                T? value = await func();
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
                T? value = func();
                return Success(value);
            }
            catch (Exception ex)
            {
                return Failure<T>(ex, errorMessage);
            }
        }
    }
}