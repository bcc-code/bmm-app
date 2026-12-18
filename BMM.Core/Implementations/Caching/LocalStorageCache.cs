using System;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading.Tasks;
using Akavache;
using BMM.Api.Framework;

namespace BMM.Core.Implementations.Caching
{
    /// <summary>
    /// Adapter over the Akavache blob cache.
    /// </summary>
    /// <remarks>
    /// Akavache assigns its SQLite operation queue only on the last line of a successful
    /// initialization, and every operation checks that queue for null *before* awaiting the
    /// initializer. A cache whose initialization failed or has not finished therefore throws
    /// "There is not a valid operation queue" instead of waiting, and because the initializer is a
    /// cached PublishLast observable it never recovers for the lifetime of the instance.
    ///
    /// None of that should take a feature down with it. Reading and writing the cache is an
    /// optimisation, so when the cache is unusable we degrade to talking to the API directly.
    /// </remarks>
    public class LocalStorageCache : ICache
    {
        private readonly IBlobCache _blobCache;
        private readonly ILogger _logger;

        public LocalStorageCache(IBlobCache blobCache, ILogger logger)
        {
            _blobCache = blobCache;
            _logger = logger;
        }

        public async Task Clear()
        {
            try
            {
                var keys = await _blobCache.GetAllKeys();
                foreach (var key in keys.Where(k => k.StartsWith("ClientCache|")))
                {
                    await _blobCache.Invalidate(key);
                }
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                // Nothing readable to clear.
                LogDeadOperationQueue(nameof(Clear), exception);
            }
        }

        public async Task<CachedItem<T>> GetOrFetchObject<T>(string key, Func<Task<T>> fetchFunc, DateTimeOffset? absoluteExpiration = null)
        {
            CachedItem<T> fetched = null;

            try
            {
                return await _blobCache
                    .GetOrFetchObject(key,
                        async () =>
                        {
                            fetched = CachedItem<T>.New(await fetchFunc.Invoke());
                            return fetched;
                        },
                        absoluteExpiration)
                    .ToTask();
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                LogDeadOperationQueue(nameof(GetOrFetchObject), exception);

                // Akavache falls back to the fetch function when the read fails and then throws again
                // while persisting the result, so the value is usually already in hand.
                return fetched ?? CachedItem<T>.New(await fetchFunc.Invoke());
            }
        }

        public async Task UpdateItem<T>(string key, CachedItem<T> item)
        {
            // InsertObject overwrites, so no invalidation is needed. The previous InvalidateObject<T>
            // call was also targeting the wrong entry: Akavache prefixes object keys by type, and the
            // value stored here is a CachedItem<T>, not a T. It only cost an extra queue operation
            // that could fail.
            await TryWrite(nameof(UpdateItem), () => _blobCache.InsertObject(key, item).ToTask());
        }

        public async Task<T> GetObject<T>(string key)
        {
            return await _blobCache.GetObject<T>(key);
        }

        public async Task<T> GetObjectSafe<T>(string key, T defaultValue)
        {
            T result = defaultValue;

            try
            {
                result = await _blobCache.GetObject<T>(key);
            }
            catch
            {
                //ignore
            }

            return result;
        }

        public async Task InsertObject<T>(string key, T obj)
        {
            await TryWrite(nameof(InsertObject), () => _blobCache.InsertObject(key, obj).ToTask());
        }

        public async Task Invalidate(string key)
        {
            await TryWrite(nameof(Invalidate), () => _blobCache.Invalidate(key).ToTask());
        }

        public async Task<bool> ContainsKeys(params string[] keys)
        {
            try
            {
                var allKeys = await _blobCache.GetAllKeys();
                return keys.All(k => allKeys.Contains(k));
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                LogDeadOperationQueue(nameof(ContainsKeys), exception);
                return false;
            }
        }

        /// <summary>
        /// Writing to the cache is best effort. Losing a write costs a later cache miss, while letting
        /// it throw used to fail whatever the caller was doing even though its data had already been
        /// fetched successfully.
        /// </summary>
        private async Task TryWrite(string operation, Func<Task> write)
        {
            try
            {
                await write.Invoke();
            }
            catch (Exception exception) when (BlobCacheDiagnostics.IsDeadOperationQueue(exception))
            {
                LogDeadOperationQueue(operation, exception);
            }
        }

        /// <summary>
        /// Once Akavache loses its operation queue every later operation fails too, so the first
        /// occurrence is the only one that says anything about the cause. Record the app lifecycle
        /// alongside it.
        /// </summary>
        private void LogDeadOperationQueue(string operation, Exception exception)
        {
            string lifecycle = string.Join(", ", BlobCacheDiagnostics.DescribeLifecycle().Select(p => $"{p.Key}={p.Value}"));

            _logger.Error(
                nameof(LocalStorageCache),
                $"Akavache operation queue is unavailable during {operation}, continuing without cache. {lifecycle}",
                exception);
        }
    }
}
