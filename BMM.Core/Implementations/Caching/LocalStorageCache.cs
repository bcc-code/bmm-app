using System;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading.Tasks;
using Akavache;
using BMM.Api.Framework;

namespace BMM.Core.Implementations.Caching
{
    public class LocalStorageCache : ICache
    {
        private readonly IBlobCache _blobCache;
        private readonly ILogger _logger;

        public LocalStorageCache(IBlobCache blobCache, ILogger logger)
        {
            _blobCache = blobCache;
            _logger = logger;
        }

        public Task Clear()
        {
            return Track(nameof(Clear),
                async () =>
                {
                    var keys = await _blobCache.GetAllKeys();
                    foreach (var key in keys.Where(k => k.StartsWith("ClientCache|")))
                    {
                        await _blobCache.Invalidate(key);
                    }
                });
        }

        public Task<CachedItem<T>> GetOrFetchObject<T>(string key, Func<Task<T>> fetchFunc, DateTimeOffset? absoluteExpiration = null)
        {
            return Track(nameof(GetOrFetchObject),
                () => _blobCache.GetOrFetchObject(key,
                        async () => CachedItem<T>.New(await fetchFunc.Invoke()),
                        absoluteExpiration)
                    .ToTask());
        }

        public Task UpdateItem<T>(string key, CachedItem<T> item)
        {
            // InsertObject overwrites, so no invalidation is needed. The previous InvalidateObject<T>
            // call was also targeting the wrong entry: Akavache prefixes object keys by type, and the
            // value stored here is a CachedItem<T>, not a T. It only cost an extra queue operation
            // that could fail.
            return Track(nameof(UpdateItem), () => _blobCache.InsertObject(key, item).ToTask());
        }

        public Task<T> GetObject<T>(string key)
        {
            return Track(nameof(GetObject), () => _blobCache.GetObject<T>(key).ToTask());
        }

        public async Task<T> GetObjectSafe<T>(string key, T defaultValue)
        {
            T result = defaultValue;

            try
            {
                result = await GetObject<T>(key);
            }
            catch
            {
                //ignore
            }

            return result;
        }

        public Task InsertObject<T>(string key, T obj)
        {
            return Track(nameof(InsertObject), () => _blobCache.InsertObject(key, obj).ToTask());
        }

        public Task Invalidate(string key)
        {
            return Track(nameof(Invalidate), () => _blobCache.Invalidate(key).ToTask());
        }

        public Task<bool> ContainsKeys(params string[] keys)
        {
            return Track(nameof(ContainsKeys),
                async () =>
                {
                    var allKeys = await _blobCache.GetAllKeys();
                    return keys.All(k => allKeys.Contains(k));
                });
        }

        private async Task<TResult> Track<TResult>(string operation, Func<Task<TResult>> action)
        {
            try
            {
                return await action.Invoke();
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                LogDeadOperationQueue(operation, exception);
                throw;
            }
        }

        private async Task Track(string operation, Func<Task> action)
        {
            try
            {
                await action.Invoke();
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                LogDeadOperationQueue(operation, exception);
                throw;
            }
        }

        /// <summary>
        /// Once Akavache loses its operation queue every later write fails too, so the first occurrence
        /// is the only one that says anything about the cause. Record the app lifecycle alongside it.
        /// </summary>
        private void LogDeadOperationQueue(string operation, Exception exception)
        {
            string lifecycle = string.Join(", ", BlobCacheDiagnostics.DescribeLifecycle().Select(p => $"{p.Key}={p.Value}"));

            _logger.Error(
                nameof(LocalStorageCache),
                $"Akavache operation queue is gone during {operation}. {lifecycle}",
                exception);
        }
    }
}
