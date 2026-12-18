using System;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Akavache;
using BMM.Api.Framework;
using BMM.Core.Implementations.Caching;
using Moq;
using NUnit.Framework;

namespace BMM.Core.Test.Unit.Implementations.Caching
{
    /// <summary>
    /// Akavache throws "There is not a valid operation queue" when its SQLite operation queue was
    /// never assigned, which happens when initialization failed or has not finished. It never
    /// recovers, so the app has to keep working without the cache instead of failing every call.
    /// </summary>
    [TestFixture]
    public class LocalStorageCacheTests
    {
        private const string Key = "ClientCache|user|DiscoverGetDocuments";

        private Mock<IBlobCache> _blobCache;
        private Mock<ILogger> _logger;
        private LocalStorageCache _cache;

        private static InvalidOperationException DeadQueue()
            => new InvalidOperationException("There is not a valid operation queue");

        [SetUp]
        public void SetUp()
        {
            _blobCache = new Mock<IBlobCache>();
            _logger = new Mock<ILogger>();
            _cache = new LocalStorageCache(_blobCache.Object, _logger.Object);
        }

        [Test]
        public void UpdateItem_ShouldNotThrow_WhenOperationQueueIsUnavailable()
        {
            // Arrange
            _blobCache
                .Setup(x => x.Insert(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset?>()))
                .Returns(Observable.Throw<System.Reactive.Unit>(DeadQueue()));

            // Act & Assert
            Assert.DoesNotThrowAsync(async () => await _cache.UpdateItem(Key, CachedItem<string>.New("value")));
            _logger.Verify(
                x => x.Error(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<bool>()),
                Times.Once);
        }

        [Test]
        public async Task UpdateItem_ShouldRethrow_WhenFailureIsUnrelatedToTheOperationQueue()
        {
            // Arrange
            _blobCache
                .Setup(x => x.Insert(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset?>()))
                .Returns(Observable.Throw<System.Reactive.Unit>(new InvalidOperationException("something else")));

            // Act & Assert
            Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _cache.UpdateItem(Key, CachedItem<string>.New("value")));
            await Task.CompletedTask;
        }

        [Test]
        public async Task GetOrFetchObject_ShouldReturnFetchedValue_WhenOperationQueueIsUnavailable()
        {
            // Arrange
            _blobCache
                .Setup(x => x.Get(It.IsAny<string>()))
                .Returns(Observable.Throw<byte[]>(DeadQueue()));
            _blobCache
                .Setup(x => x.Insert(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset?>()))
                .Returns(Observable.Throw<System.Reactive.Unit>(DeadQueue()));

            int fetchCount = 0;

            // Act
            var result = await _cache.GetOrFetchObject(Key,
                () =>
                {
                    fetchCount++;
                    return Task.FromResult("from the api");
                });

            // Assert
            Assert.AreEqual("from the api", result.Item);
            Assert.AreEqual(1, fetchCount, "the value should not be fetched twice when only caching failed");
        }

        [Test]
        public async Task ContainsKeys_ShouldReportNothingCached_WhenOperationQueueIsUnavailable()
        {
            // Arrange
            _blobCache
                .Setup(x => x.GetAllKeys())
                .Returns(Observable.Throw<System.Collections.Generic.IEnumerable<string>>(DeadQueue()));

            // Act
            bool result = await _cache.ContainsKeys(Key);

            // Assert
            Assert.IsFalse(result);
        }
    }
}
