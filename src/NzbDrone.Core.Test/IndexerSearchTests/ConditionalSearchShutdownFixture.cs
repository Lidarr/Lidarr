using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Music;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class ConditionalSearchShutdownFixture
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

        private static AlbumSearchCommand Conditional(CancellationToken token)
        {
            var command = Conditional();
            command.CoordinationCancellationToken = token;
            return command;
        }

        [Test]
        public async Task should_not_dispatch_pre_cancelled_conditional_search()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var action = () => _service.ExecuteAlbumSearchAsync(Conditional(cancellation.Token));
            await action.Should().ThrowAsync<OperationCanceledException>();
            _releases.Verify(s => s.AlbumSearch(It.IsAny<int>(), false, It.IsAny<bool>(), false), Times.Never());
        }

        [Test]
        public async Task should_cancel_conditional_album_waiter_without_interrupting_owner()
        {
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).Returns(release.Task);
            var owner = _service.ExecuteAlbumSearchAsync(Conditional());
            var waiter = _service.ExecuteAlbumSearchAsync(Conditional(cancellation.Token));

            try
            {
                waiter.IsCompleted.Should().BeFalse();
                cancellation.Cancel();
                var action = () => waiter.WaitAsync(TimeSpan.FromSeconds(10));
                await action.Should().ThrowAsync<OperationCanceledException>();
                owner.IsCompleted.Should().BeFalse();
                _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Once());
            }
            finally
            {
                release.TrySetResult(_processed);
                await owner.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        [Test]
        public async Task should_cancel_conditional_artist_waiter_without_interrupting_owner()
        {
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var owner = ArtistSearchScope.Shared.RunAsync(42, true, () => release.Task);
            var waiter = _service.ExecuteAlbumSearchAsync(Conditional(cancellation.Token));

            try
            {
                waiter.IsCompleted.Should().BeFalse();
                cancellation.Cancel();
                var action = () => waiter.WaitAsync(TimeSpan.FromSeconds(10));
                await action.Should().ThrowAsync<OperationCanceledException>();
                owner.IsCompleted.Should().BeFalse();
                _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Never());
            }
            finally
            {
                release.TrySetResult();
                await owner.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        [Test]
        public async Task should_not_dispatch_if_cancelled_during_eligibility_check()
        {
            using var cancellation = new CancellationTokenSource();
            _queue.Setup(s => s.GetQueue()).Returns(() =>
            {
                cancellation.Cancel();
                return new List<NzbDrone.Core.Queue.Queue>();
            });

            var action = () => _service.ExecuteAlbumSearchAsync(Conditional(cancellation.Token));
            await action.Should().ThrowAsync<OperationCanceledException>();
            _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Never());
        }

        [Test]
        public async Task should_finish_decision_processing_for_already_dispatched_search()
        {
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource<List<DownloadDecision>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _releases.Setup(s => s.AlbumSearch(1003, false, false, false)).Returns(release.Task);
            var owner = _service.ExecuteAlbumSearchAsync(Conditional(cancellation.Token));

            try
            {
                _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Once());
                cancellation.Cancel();
                owner.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult(new List<DownloadDecision>());
                await owner.WaitAsync(TimeSpan.FromSeconds(10));
            }

            _decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Once());
        }

        [Test]
        public async Task should_preserve_native_search_execution()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var command = new AlbumSearchCommand(new List<int> { 1003 })
            {
                CoordinationCancellationToken = cancellation.Token
            };

            await _service.ExecuteAlbumSearchAsync(command);
            _releases.Verify(s => s.AlbumSearch(1003, false, false, false), Times.Once());
        }
    }
}
