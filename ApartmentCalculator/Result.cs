using ApartmentCalculator.Interfaces;
using System.Runtime.CompilerServices;

namespace ApartmentCalculator
{
    /// <summary>
    /// Реализация паттерна Result для безопасной обработки операций
    /// </summary>
    /// <typeparam name="T">Тип значения результата</typeparam>
    public class Result<T> : IResult<T>
    {
        private readonly T? _value;
        private readonly string? _error;

        private Result(bool isSuccess, T? value, string? error)
        {
            IsSuccess = isSuccess;
            _value = value;
            _error = error;
        }

        public bool IsSuccess { get; }
        public T? Value => IsSuccess ? _value : throw new InvalidOperationException("Нельзя получить Value из неуспешного результата");
        public string? Error => IsSuccess ? null : _error ?? "Неизвестная ошибка";

        public void Match(Action<T> onSuccess, Action<string> onError)
        {
            if (IsSuccess)
            {
                onSuccess(_value!);
            }
            else
            {
                onError(_error!);
            }
        }

        public IResult<TResult> Map<TResult>(Func<T, TResult> mapper)
        {
            if (IsSuccess)
            {
                try
                {
                    return Result.Success(mapper(_value!));
                }
                catch (Exception ex)
                {
                    return Result.Failure<TResult>($"Ошибка при преобразовании: {ex.Message}");
                }
            }
            else
            {
                return Result.Failure<TResult>(_error!);
            }
        }

        public IResult<T> OnSuccess(Action<T> action)
        {
            if (IsSuccess)
            {
                try
                {
                    action(_value!);
                }
                catch (Exception ex)
                {
                    // Логирование ошибки в onSuccess
                    Console.Error.WriteLine($"Ошибка в OnSuccess: {ex.Message}");
                }
            }
            return this;
        }

        public IResult<T> OnError(Action<string> action)
        {
            if (!IsSuccess)
            {
                try
                {
                    action(_error!);
                }
                catch (Exception ex)
                {
                    // Логирование ошибки в onError
                    Console.Error.WriteLine($"Ошибка в OnError: {ex.Message}");
                }
            }
            return this;
        }

        public override string ToString()
        {
            return IsSuccess 
                ? $"Success: {(_value?.ToString() ?? "null")}" 
                : $"Failure: {_error}";
        }
    }

    /// <summary>
    /// Статический класс для создания результатов
    /// </summary>
    public static class Result
    {
        private static readonly IResultFactory _factory = new ResultFactory();

        /// <summary>
        /// Получить фабрику результатов
        /// </summary>
        public static IResultFactory Factory => _factory;

        /// <summary>
        /// Создать успешный результат
        /// </summary>
        public static IResult<T> Success<T>(T value) => new Result<T>(true, value, null);

        /// <summary>
        /// Создать результат с ошибкой
        /// </summary>
        public static IResult<T> Failure<T>(string error) => new Result<T>(false, default, error);

        /// <summary>
        /// Создать результат с ошибкой из исключения
        /// </summary>
        public static IResult<T> Failure<T>(Exception ex, string? customMessage = null) => 
            new Result<T>(false, default, customMessage ?? ex.Message);
    }

    /// <summary>
    /// Реализация фабрики результатов
    /// </summary>
    internal class ResultFactory : IResultFactory
    {
        public IResult<T> Success<T>(T value) => new Result<T>(true, value, null);
        public IResult<T> Failure<T>(string error) => new Result<T>(false, default, error);
    }

    /// <summary>
    /// Расширения для работы с Result
    /// </summary>
    public static class ResultExtensions
    {
        /// <summary>
        /// Асинхронно выполнить функцию и обернуть результат в Result
        /// </summary>
        public static async Task<IResult<T>> TryAsync<T>(Func<Task<T>> func, string? errorMessage = null)
        {
            try
            {
                var value = await func();
                return Result.Success(value);
            }
            catch (Exception ex)
            {
                return Result.Failure<T>(ex, errorMessage);
            }
        }

        /// <summary>
        /// Синхронно выполнить функцию и обернуть результат в Result
        /// </summary>
        public static IResult<T> Try<T>(Func<T> func, string? errorMessage = null)
        {
            try
            {
                var value = func();
                return Result.Success(value);
            }
            catch (Exception ex)
            {
                return Result.Failure<T>(ex, errorMessage);
            }
        }

        /// <summary>
        /// Проверить условие и вернуть Result
        /// </summary>
        public static IResult<T> Ensure<T>(T value, Func<T, bool> predicate, string errorMessage)
        {
            if (predicate(value))
            {
                return Result.Success(value);
            }
            return Result.Failure<T>(errorMessage);
        }

        /// <summary>
        /// Преобразовать nullable значение в Result
        /// </summary>
        public static IResult<T> FromNullable<T>(T? value, string errorMessage) where T : class
        {
            return value != null ? Result.Success(value) : Result.Failure<T>(errorMessage);
        }

        /// <summary>
        /// Преобразовать nullable value type в Result
        /// </summary>
        public static IResult<T> FromNullable<T>(T? value, string errorMessage) where T : struct
        {
            return value.HasValue ? Result.Success(value.Value) : Result.Failure<T>(errorMessage);
        }
    }
}