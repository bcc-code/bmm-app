using BMM.Core.Implementations.Device;

namespace BMM.Core.Implementations.Caching
{
    /// <summary>
    /// Diagnostics for the Akavache "There is not a valid operation queue" failures.
    /// Akavache throws that once a cache's SQLite operation queue has been disposed, after which every
    /// further write against the same <see cref="Akavache.BlobCache"/> singleton fails for the rest of
    /// the process. Nothing in this app calls BlobCache.Shutdown(), and Akavache 10 registers no iOS
    /// lifecycle hooks of its own, so we record the app lifecycle transitions to establish whether the
    /// queue dies when the app is backgrounded.
    /// </summary>
    public static class BlobCacheDiagnostics
    {
        private const string DeadOperationQueueMessage = "There is not a valid operation queue";

        private static readonly DateTime ProcessStartedAtUtc = DateTime.UtcNow;
        private static int _timesBackgrounded;
        private static DateTime? _lastBackgroundedAtUtc;
        private static DateTime? _lastForegroundedAtUtc;

        public static void Start()
        {
            ApplicationStateWatcher.ApplicationStateChanged -= OnApplicationStateChanged;
            ApplicationStateWatcher.ApplicationStateChanged += OnApplicationStateChanged;
        }

        private static void OnApplicationStateChanged(ApplicationState state)
        {
            if (state == ApplicationState.Background)
            {
                _timesBackgrounded++;
                _lastBackgroundedAtUtc = DateTime.UtcNow;
            }
            else
            {
                _lastForegroundedAtUtc = DateTime.UtcNow;
            }
        }

        /// <summary>
        /// True when the cache has become permanently unusable, as opposed to a one-off write failure.
        /// </summary>
        public static bool IsDeadOperationQueue(Exception exception)
        {
            return exception is InvalidOperationException
                   && exception.Message.Contains(DeadOperationQueueMessage, StringComparison.Ordinal);
        }

        public static IDictionary<string, string> DescribeLifecycle()
        {
            return new Dictionary<string, string>
            {
                {"ApplicationState", ApplicationStateWatcher.State.ToString()},
                {"TimesBackgrounded", _timesBackgrounded.ToString()},
                {"SecondsSinceProcessStart", SecondsSince(ProcessStartedAtUtc)},
                {"SecondsSinceLastBackgrounded", SecondsSince(_lastBackgroundedAtUtc)},
                {"SecondsSinceLastForegrounded", SecondsSince(_lastForegroundedAtUtc)}
            };
        }

        private static string SecondsSince(DateTime? moment)
        {
            return moment.HasValue
                ? ((int)(DateTime.UtcNow - moment.Value).TotalSeconds).ToString()
                : "never";
        }
    }
}
