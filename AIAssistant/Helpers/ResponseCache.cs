using System.Collections.Concurrent;

namespace AIAssistant.Helpers
{
    public sealed class ResponseCache
    {
        private readonly TimeSpan _expiration;
        private readonly ConcurrentDictionary<string, (DateTime created, Task<string> task)> _cache = new();

        public ResponseCache(TimeSpan expiration)
        {
            _expiration = expiration <= TimeSpan.Zero ? TimeSpan.FromMinutes(5) : expiration;
        }

        public Task<string> GetOrAddAsync(string key, Func<Task<string>> factory)
        {
            // удаляем просроченные записи
            if (_cache.TryGetValue(key, out (DateTime created, Task<string> task) existing))
            {
                if (DateTime.UtcNow - existing.created <= _expiration)
                {
                    return existing.task;
                }
                _ = _cache.TryRemove(key, out _);
            }

            Task<string> task = factory();
            _cache[key] = (DateTime.UtcNow, task);
            return task;
        }
    }
}


