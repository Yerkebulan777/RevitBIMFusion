using System.Net.Http;

namespace AIAssistant.Helpers
{
    public static class RetryHelper
    {
        public static async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> action, int maxRetries, int delayMs)
        {
            HttpRequestException? lastException = null;

            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    return await action();
                }
                catch (HttpRequestException ex)
                {
                    lastException = ex;

                    // Если это последняя попытка, пробрасываем исключение
                    if (i >= maxRetries - 1)
                    {
                        break;
                    }

                    // Exponential backoff: задержка увеличивается с каждой попыткой
                    await Task.Delay(delayMs * (i + 1));
                }
            }

            // Бросаем исключение с контекстом
            throw new InvalidOperationException(
                $"Operation failed after {maxRetries} retries. See inner exception for details.",
                lastException
            );
        }
    }
}