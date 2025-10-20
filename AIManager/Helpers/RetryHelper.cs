using System.Net.Http;

namespace AIModelManager.Helpers
{
    public static class RetryHelper
    {
        public static async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> action, int maxRetries, int delayMs)
        {
            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    return await action();
                }
                catch (HttpRequestException) when (i < maxRetries - 1)
                {
                    await Task.Delay(delayMs * (i + 1));
                }
            }
            throw new Exception("Max retries exceeded.");
        }
    }
}
