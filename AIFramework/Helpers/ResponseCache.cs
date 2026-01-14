using System.Collections.Concurrent;

namespace AIFramework.Helpers
{
    /// <summary>
    /// Thread-safe cache for storing task results with automatic expiration.
    /// </summary>
    public sealed class ResponseCache
    {
        private readonly TimeSpan _expiration;
        private readonly ConcurrentDictionary<string, (DateTime created, Task<string> task)> _cache = new();

        /// <summary>
        /// Creates a new ResponseCache instance.
        /// </summary>
        /// <param name="expiration">The time span after which cached entries expire. If zero or negative, defaults to 5 minutes.</param>
        public ResponseCache(TimeSpan expiration)
        {
            _expiration = expiration <= TimeSpan.Zero ? TimeSpan.FromMinutes(5) : expiration;
        }

        /// <summary>
        /// Gets a cached task result or creates a new one using the provided factory.
        /// </summary>
        /// <param name="key">The cache key.</param>
        /// <param name="factory">A factory function that creates the task if the cache misses or entry has expired.</param>
        /// <returns>The cached or newly created task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when key or factory is null.</exception>
        public Task<string> GetOrAddAsync(string key, Func<Task<string>> factory)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            // Check if entry exists and is not expired
            if (_cache.TryGetValue(key, out (DateTime created, Task<string> task) existing))
            {
                if (DateTime.UtcNow - existing.created <= _expiration)
                {
                    return existing.task;
                }

                // Remove expired entry
                _ = _cache.TryRemove(key, out _);
            }

            // Create new cached task
            Task<string> task = factory();
            _cache[key] = (DateTime.UtcNow, task);
            return task;
        }

        /// <summary>
        /// Clears the cache, removing all entries.
        /// </summary>
        public void Clear()
        {
            _cache.Clear();
        }

        /// <summary>
        /// Gets the number of items currently in the cache.
        /// </summary>
        public int Count => _cache.Count;
    }
}
