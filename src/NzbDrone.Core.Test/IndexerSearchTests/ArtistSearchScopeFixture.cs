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
    public class ArtistSearchScopeFixture
    {
        private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

        [TestCase(42, 42, true)]
        [TestCase(42, 43, false)]
        [TestCase(0, 43, true)]
        [TestCase(42, 0, true)]
        public async Task should_coordinate_artist_and_album_scopes(int albumArtist, int artist, bool conflicts)
        {
            var scope = new ArtistSearchScope();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = scope.RunAsync(albumArtist, false, () => release.Task);
            var second = scope.RunAsync(artist, true, () => Task.CompletedTask);

            try
            {
                second.IsCompleted.Should().Be(!conflicts);
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, second).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_keep_different_albums_of_same_artist_concurrent()
        {
            var scope = new ArtistSearchScope();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = scope.RunAsync(42, false, () => release.Task);

            try
            {
                await scope.RunAsync(42, false, () => Task.CompletedTask).WaitAsync(_timeout);
                first.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await first.WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_release_artist_scope_after_failure()
        {
            var scope = new ArtistSearchScope();
            var action = () => scope.RunAsync(42, true, () => Task.FromException(new InvalidOperationException("Synthetic failure")));
            await action.Should().ThrowAsync<InvalidOperationException>();
            await scope.RunAsync(42, false, () => Task.CompletedTask).WaitAsync(_timeout);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task should_coordinate_native_handlers_through_decision_processing(bool artistFirst)
        {
            var releases = new Mock<ISearchForReleases>();
            var albums = new Mock<IAlbumService>();
            var decisions = new Mock<IProcessDownloadDecisions>();
            var release = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var processed = new ProcessedDecisions(new List<DownloadDecision>(), new List<DownloadDecision>(), new List<DownloadDecision>());
            var calls = 0;
            albums.Setup(s => s.GetAlbum(1101)).Returns(new Album { Id = 1101, Artist = new Artist { Id = 42 } });
            releases.Setup(s => s.AlbumSearch(1101, false, false, false)).ReturnsAsync(new List<DownloadDecision>());
            releases.Setup(s => s.ArtistSearch(42, false, false, false)).ReturnsAsync(new List<DownloadDecision>());
            decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()))
                .Returns(() => ++calls == 1 ? release.Task : Task.FromResult(processed));
            var albumService = new AlbumSearchService(releases.Object, albums.Object, Mock.Of<IAlbumCutoffService>(), Mock.Of<IQueueService>(), decisions.Object, LogManager.GetLogger(nameof(AlbumSearchService)));
            var artistService = new ArtistSearchService(releases.Object, decisions.Object, LogManager.GetLogger(nameof(ArtistSearchService)));
            var albumCommand = new AlbumSearchCommand(new List<int> { 1101 });
            var artistCommand = new ArtistSearchCommand { ArtistId = 42 };
            var first = artistFirst ? artistService.ExecuteArtistSearchAsync(artistCommand) : albumService.ExecuteAlbumSearchAsync(albumCommand);
            var second = artistFirst ? albumService.ExecuteAlbumSearchAsync(albumCommand) : artistService.ExecuteArtistSearchAsync(artistCommand);

            try
            {
                first.IsCompleted.Should().BeFalse();
                second.IsCompleted.Should().BeFalse();
                releases.Verify(s => s.AlbumSearch(1101, false, false, false), Times.Exactly(artistFirst ? 0 : 1));
                releases.Verify(s => s.ArtistSearch(42, false, false, false), Times.Exactly(artistFirst ? 1 : 0));
                decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Once());
            }
            finally
            {
                release.TrySetResult(processed);
                await Task.WhenAll(first, second).WaitAsync(_timeout);
            }

            releases.Verify(s => s.AlbumSearch(1101, false, false, false), Times.Once());
            releases.Verify(s => s.ArtistSearch(42, false, false, false), Times.Once());
        }

        [Test]
        public async Task should_not_overtake_older_conflicting_waiter()
        {
            var scope = new ArtistSearchScope();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var olderEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var olderRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = scope.RunAsync(42, false, () => release.Task);
            var older = scope.RunAsync(42, true, () =>
            {
                olderEntered.SetResult();
                return olderRelease.Task;
            });
            var newer = scope.RunAsync(42, false, () => Task.CompletedTask);

            try
            {
                older.IsCompleted.Should().BeFalse();
                newer.IsCompleted.Should().BeFalse();
                release.TrySetResult();
                await olderEntered.Task.WaitAsync(_timeout);
                newer.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                olderRelease.TrySetResult();
                await Task.WhenAll(first, older, newer).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_remove_cancelled_waiter_without_releasing_active_owner()
        {
            var scope = new ArtistSearchScope();
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = scope.RunAsync(42, false, () => release.Task);
            var older = scope.RunAsync(42, true, () => Task.CompletedTask, cancellation.Token);
            var newer = scope.RunAsync(42, false, () => Task.CompletedTask);

            try
            {
                newer.IsCompleted.Should().BeFalse();
                cancellation.Cancel();
                var action = () => older.WaitAsync(_timeout);
                await action.Should().ThrowAsync<OperationCanceledException>();
                await newer.WaitAsync(_timeout);
                first.IsCompleted.Should().BeFalse();
            }
            finally
            {
                cancellation.Cancel();
                release.TrySetResult();
                await Task.WhenAll(first, newer).WaitAsync(_timeout);
            }
        }
    }
}
