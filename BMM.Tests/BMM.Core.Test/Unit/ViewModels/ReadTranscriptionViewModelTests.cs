using System;
using System.Threading.Tasks;
using BMM.Core.GuardedActions.Transcriptions.Interfaces;
using BMM.Core.Implementations.Analytics;
using BMM.Core.Implementations.UI;
using BMM.Core.Models.Player.Lyrics;
using BMM.Core.NewMediaPlayer.Abstractions;
using BMM.Core.Test.Unit.ViewModels.Base;
using BMM.Core.ViewModels;
using Moq;
using NUnit.Framework;

namespace BMM.Core.Test.Unit.ViewModels
{
    /// <summary>
    /// The header on this screen is part of the screen chrome, so it is tappable before
    /// <see cref="IPrepareReadTranscriptionsAction"/> has populated the view model - and stays
    /// tappable when that action fails. It used to dereference a null LyricsLink there.
    /// </summary>
    [TestFixture]
    public class ReadTranscriptionViewModelTests : BaseViewModelTests
    {
        private Mock<IMediaPlayer> _mediaPlayer;
        private Mock<IPrepareReadTranscriptionsAction> _prepareReadTranscriptionsAction;
        private Mock<IAdjustHighlightedTranscriptionsAction> _adjustHighlightedTranscriptionsAction;
        private Mock<IUriOpener> _uriOpener;

        public override void SetUp()
        {
            base.SetUp();
            _mediaPlayer = new Mock<IMediaPlayer>();
            _prepareReadTranscriptionsAction = new Mock<IPrepareReadTranscriptionsAction>();
            _adjustHighlightedTranscriptionsAction = new Mock<IAdjustHighlightedTranscriptionsAction>();
            _uriOpener = new Mock<IUriOpener>();
        }

        private ReadTranscriptionViewModel BuildViewModel()
        {
            return new ReadTranscriptionViewModel(
                _mediaPlayer.Object,
                _prepareReadTranscriptionsAction.Object,
                _adjustHighlightedTranscriptionsAction.Object,
                new Mock<IAnalytics>().Object,
                _uriOpener.Object);
        }

        /// <summary>
        /// <see cref="BMM.Core.Helpers.ExceptionHandlingCommand"/> swallows throws into
        /// <see cref="BMM.Core.Implementations.Exceptions.IExceptionHandler"/>, so asserting on
        /// the side effect alone would pass even when the command threw.
        /// </summary>
        private void AssertNothingWasThrown()
        {
            ExceptionHandler.Verify(x => x.HandleException(It.IsAny<Exception>()), Times.Never);
        }

        [Test]
        public void LyricsLink_IsNeverNull_BeforeInitialization()
        {
            var viewModel = BuildViewModel();

            Assert.That(viewModel.LyricsLink, Is.Not.Null);
            Assert.That(viewModel.LyricsLink.LyricsLinkType, Is.EqualTo(LyricsLinkType.None));
        }

        [Test]
        public async Task HeaderClickedCommand_DoesNothing_WhenLyricsLinkWasNeverLoaded()
        {
            var viewModel = BuildViewModel();

            await viewModel.HeaderClickedCommand.ExecuteAsync();

            _uriOpener.Verify(x => x.OpenUri(It.IsAny<Uri>()), Times.Never);
            AssertNothingWasThrown();
        }

        [Test]
        public async Task HeaderClickedCommand_DoesNothing_WhenLyricsLinkIsExplicitlyNull()
        {
            var viewModel = BuildViewModel();
            viewModel.LyricsLink = null;

            await viewModel.HeaderClickedCommand.ExecuteAsync();

            _uriOpener.Verify(x => x.OpenUri(It.IsAny<Uri>()), Times.Never);
            AssertNothingWasThrown();
        }

        [Test]
        public async Task HeaderClickedCommand_DoesNothing_WhenLinkIsEmpty()
        {
            var viewModel = BuildViewModel();
            viewModel.LyricsLink = new LyricsLink(LyricsLinkType.Generic, string.Empty);

            await viewModel.HeaderClickedCommand.ExecuteAsync();

            _uriOpener.Verify(x => x.OpenUri(It.IsAny<Uri>()), Times.Never);
            AssertNothingWasThrown();
        }

        [Test]
        public async Task HeaderClickedCommand_DoesNothing_WhenTrackIsAutoTranscribed()
        {
            var viewModel = BuildViewModel();
            viewModel.IsAutoTranscribed = true;
            viewModel.LyricsLink = new LyricsLink(LyricsLinkType.SongTreasures, "https://example.org/song/1");

            await viewModel.HeaderClickedCommand.ExecuteAsync();

            _uriOpener.Verify(x => x.OpenUri(It.IsAny<Uri>()), Times.Never);
            AssertNothingWasThrown();
        }

        [Test]
        public async Task HeaderClickedCommand_OpensTheLink_WhenOneIsAvailable()
        {
            const string link = "https://example.org/song/1";
            var viewModel = BuildViewModel();
            viewModel.LyricsLink = new LyricsLink(LyricsLinkType.SongTreasures, link);

            await viewModel.HeaderClickedCommand.ExecuteAsync();

            _uriOpener.Verify(x => x.OpenUri(It.Is<Uri>(uri => uri.AbsoluteUri == link)), Times.Once);
            AssertNothingWasThrown();
        }
    }
}
