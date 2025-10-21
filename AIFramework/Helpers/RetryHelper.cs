#nullable enable

using System.Net.Http;

namespace AIFramework.Helpers
{
    /// <summary>
    /// Helper class for executing operations with exponential backoff retry logic.
    /// </summary>
    public static class RetryHelper
    {
        /// <summary>
        /// Executes an asynchronous action with retry logic and exponential backoff.
        /// </summary>
        public static async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> action, int maxRetries, int delayMs)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (maxRetries < 1)
            {
                throw new ArgumentException("Max retries must be at least 1.", nameof(maxRetries));
            }

            if (delayMs < 0)
            {
                throw new ArgumentException("Delay cannot be negative.", nameof(delayMs));
            }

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

                    // If this is the last attempt, don't retry
                    if (i >= maxRetries - 1)
                    {
                        break;
                    }

                    // Exponential backoff: delay increases with each attempt
                    await Task.Delay(delayMs * (i + 1));
                }
            }

            // Throw with context
            throw new InvalidOperationException(
                $"Operation failed after {maxRetries} retries. See inner exception for details.",
                lastException
            );
        }
    }
}
