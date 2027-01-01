using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Music;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class ConditionalAlbumEligibilityFixture
    {
        private Mock<ISearchForReleases> _releases;
        private Mock<IAlbumService> _albums;
        private Mock<IQueueService> _queue;
        private Mock<IProcessDownloadDecisions> _decisions;
        private AlbumSearchService _service;
        private Album _album;
        private ProcessedDecisions _processed;

        [SetUp]
        public void Setup()
        {
            _releases = new Mock<ISearchForReleases>();
            _albums = new Mock<IAlbumService>();
            _queue = new Mock<IQueueService>();
            _decisions = new Mock<IProcessDownloadDecisions>();
            _album = new Album { Id = 1003, Monitored = true, Artist = new Artist { Id = 42, Monitored = true } };
            _processed = new ProcessedDecisions(new List<DownloadDecision>(), new List<DownloadDecision>(), new List<DownloadDecision>());
            _albums.Setup(s => s.GetAlbum(1003)).Returns(_album);
            _queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue>());
            _releases.Setup(s => s.AlbumSearch(1003, false, It.IsAny<bool>(), false)).ReturnsAsync(new List<DownloadDecision>());
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).ReturnsAsync(_processed);
            _service = new AlbumSearchService(_releases.Object, _albums.Object, Mock.Of<IAlbumCutoffService>(), _queue.Object, _decisions.Object, LogManager.GetLogger(nameof(AlbumSearchService)));
        }

        private static AlbumSearchCommand Conditional()
        {
            return new AlbumSearchCommand(new List<int> { 1003 }) { IsConditionalSearch = true };
        }

        [TestCase("eligible", true)]
        [TestCase("album-unmonitored", false)]
        [TestCase("artist-unmonitored", false)]
        [TestCase("missing", false)]
        [TestCase("queued", false)]
        [TestCase("unknown-queue-item", false)]
        [TestCase("unavailable-queue", false)]
        [TestCase("wrong-id", false)]
        [TestCase("unrelated-queue", true)]
        public async Task should_revalidate_conditional_search(string state, bool eligible)
        {
            switch (state)
            {
                case "album-unmonitored":
                    _album.Monitored = false;
                    break;
                case "artist-unmonitored":
                    _album.Artist.Value.Monitored = false;
                    break;
                case "missing":
                    _albums.Setup(s => s.GetAlbum(1003)).Returns((Album)null);
                    break;
                case "queued":
                    _queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue> { new NzbDrone.Core.Queue.Queue { Album = _album } });
                    break;
                case "unknown-queue-item":
                    _queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue> { new NzbDrone.Core.Queue.Queue() });
                    break;
                case "unavailable-queue":
                    _queue.Setup(s => s.GetQueue()).Returns((List<NzbDrone.Core.Queue.Queue>)null);
                    break;
                case "wrong-id":
                    _album.Id = 1004;
                    break;
                case "unrelated-queue":
                    _queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue> { new NzbDrone.Core.Queue.Queue { Album = new Album { Id = 1004 } } });
                    break;
            }

            await _service.ExecuteAlbumSearchAsync(Conditional());

            _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Exactly(eligible ? 1 : 0));
            _decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Exactly(eligible ? 1 : 0));
        }

        [Test]
        public async Task should_skip_deleted_album()
        {
            _albums.Setup(s => s.GetAlbum(1003)).Throws(new ModelNotFoundException(typeof(Album), 1003));

            await _service.ExecuteAlbumSearchAsync(Conditional());

            _releases.Verify(s => s.AlbumSearch(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public async Task should_revalidate_after_waiting_for_native_search()
        {
            var release = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).Returns(release.Task);
            var first = _service.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { 1003 }));
            var second = _service.ExecuteAlbumSearchAsync(Conditional());

            try
            {
                first.IsCompleted.Should().BeFalse();
                second.IsCompleted.Should().BeFalse();
                _albums.Verify(s => s.GetAlbum(1003), Times.Once());
                _album.Monitored = false;
            }
            finally
            {
                release.TrySetResult(_processed);
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
            }

            _albums.Verify(s => s.GetAlbum(1003), Times.Exactly(3));
            _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Once());
            _decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Once());
        }

        [Test]
        public async Task should_preserve_ordinary_manual_search()
        {
            _album.Monitored = false;
            _queue.Setup(s => s.GetQueue()).Returns((List<NzbDrone.Core.Queue.Queue>)null);
            var command = new AlbumSearchCommand(new List<int> { 1003 }) { Trigger = CommandTrigger.Manual };

            await _service.ExecuteAlbumSearchAsync(command);

            _releases.Verify(s => s.AlbumSearch(1003, false, true, false), Times.Once());
            _albums.Verify(s => s.GetAlbum(It.IsAny<int>()), Times.Once());
            _queue.Verify(s => s.GetQueue(), Times.Never());
        }

        [TestCase(0)]
        [TestCase(2)]
        public async Task should_skip_malformed_conditional_command(int count)
        {
            var ids = count == 0 ? new List<int>() : new List<int> { 1003, 1004 };
            var command = new AlbumSearchCommand(ids) { IsConditionalSearch = true };

            await _service.ExecuteAlbumSearchAsync(command);

            _releases.Verify(s => s.AlbumSearch(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }
    }
}
