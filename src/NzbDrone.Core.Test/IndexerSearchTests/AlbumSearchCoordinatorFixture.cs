using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Music;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class AlbumSearchCoordinatorFixture
    {
        [Test]
        public async Task should_serialize_operations_for_the_same_album()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var first = coordinator.RunAsync(1001, () => release.Task);
            var operation = () =>
            {
                calls++;
                return Task.CompletedTask;
            };
            var second = coordinator.RunAsync(1001, operation);

            try
            {
                second.IsCompleted.Should().BeFalse();
                calls.Should().Be(0);
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
            }

            calls.Should().Be(1);
        }

        [Test]
        public async Task should_allow_unrelated_albums_to_execute_concurrently()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunAsync(1001, () => release.Task);

            try
            {
                await coordinator.RunAsync(1002, () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10));
                first.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await first.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        [Test]
        public async Task should_release_album_after_operation_failure()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunAsync(1001, () => release.Task);
            var second = coordinator.RunAsync(1001, () => Task.CompletedTask);
            release.SetException(new InvalidOperationException("Synthetic failure"));

            var action = () => first;
            await action.Should().ThrowAsync<InvalidOperationException>();
            await second.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Test]
        public async Task should_cancel_waiter_without_releasing_current_owner()
        {
            var coordinator = new AlbumSearchCoordinator();
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var first = coordinator.RunAsync(1001, () => release.Task);
            var operation = () =>
            {
                calls++;
                return Task.CompletedTask;
            };
            var waiting = coordinator.RunAsync(1001, operation, cancellation.Token);
            var third = coordinator.RunAsync(1001, operation);

            try
            {
                cancellation.Cancel();
                var action = () => waiting.WaitAsync(TimeSpan.FromSeconds(10));
                await action.Should().ThrowAsync<OperationCanceledException>();
                third.IsCompleted.Should().BeFalse();
                calls.Should().Be(0);
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, third).WaitAsync(TimeSpan.FromSeconds(10));
            }

            calls.Should().Be(1);
        }

        [Test]
        public async Task should_not_execute_a_pre_cancelled_request()
        {
            var coordinator = new AlbumSearchCoordinator();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var calls = 0;
            var operation = () =>
            {
                calls++;
                return Task.CompletedTask;
            };
            var action = () => coordinator.RunAsync(1001, operation, cancellation.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            calls.Should().Be(0);
            await coordinator.RunAsync(1001, () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task should_serialize_native_handlers_through_decision_processing(bool bulk)
        {
            var releases = new Mock<ISearchForReleases>();
            var albums = new Mock<IAlbumService>();
            var queue = new Mock<IQueueService>();
            var decisions = new Mock<IProcessDownloadDecisions>();
            var release = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var processed = new ProcessedDecisions(new List<DownloadDecision>(), new List<DownloadDecision>(), new List<DownloadDecision>());
            var calls = 0;

            releases.Setup(s => s.AlbumSearch(1002, false, false, false))
                .ReturnsAsync(new List<DownloadDecision>());
            albums.Setup(s => s.AlbumsWithoutFiles(It.IsAny<PagingSpec<Album>>()))
                .Returns(new PagingSpec<Album> { Records = new List<Album> { new Album { Id = 1002, Monitored = true } } });
            queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue>());
            decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()))
                .Returns(() => Interlocked.Increment(ref calls) == 1 ? release.Task : Task.FromResult(processed));

            var firstService = new AlbumSearchService(releases.Object, albums.Object, Mock.Of<IAlbumCutoffService>(), queue.Object, decisions.Object, LogManager.GetLogger(nameof(AlbumSearchService)));
            var secondService = new AlbumSearchService(releases.Object, albums.Object, Mock.Of<IAlbumCutoffService>(), queue.Object, decisions.Object, LogManager.GetLogger(nameof(AlbumSearchService)));
            var first = firstService.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { 1002 }));
            var second = bulk ? secondService.ExecuteMissingAlbumSearchAsync(new MissingAlbumSearchCommand()) : secondService.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { 1002 }));

            try
            {
                first.IsCompleted.Should().BeFalse();
                second.IsCompleted.Should().BeFalse();
                releases.Verify(s => s.AlbumSearch(1002, false, false, false), Times.Once());
                decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Once());
            }
            finally
            {
                release.TrySetResult(processed);
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
            }

            releases.Verify(s => s.AlbumSearch(1002, false, false, false), Times.Exactly(2));
            decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Exactly(2));
        }
    }
}
