using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Music;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    [NonParallelizable]
    public class ConditionalSearchIntegrationFixture : DbTest
    {
        private const int AlbumId = 82001;
        private Mock<ISearchForReleases> _releases;
        private Mock<IProcessDownloadDecisions> _decisions;
        private AlbumSearchService _handler;
        private ProcessedDecisions _processed;
        private CommandRepository _repository;

        [SetUp]
        public void Setup()
        {
            _repository = Mocker.Resolve<CommandRepository>();
            var album = new Album { Id = AlbumId, Monitored = true, Artist = new Artist { Id = 82002, Monitored = true } };
            var albums = new Mock<IAlbumService>();
            albums.Setup(s => s.GetAlbum(AlbumId)).Returns(album);
            var queue = new Mock<IQueueService>();
            queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue>());
            _releases = new Mock<ISearchForReleases>();
            _decisions = new Mock<IProcessDownloadDecisions>();
            _processed = new ProcessedDecisions(new List<DownloadDecision>(), new List<DownloadDecision>(), new List<DownloadDecision>());
            _releases.Setup(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false)).ReturnsAsync(new List<DownloadDecision>());
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).ReturnsAsync(_processed);
            _handler = new AlbumSearchService(_releases.Object, albums.Object, Mock.Of<IAlbumCutoffService>(), queue.Object, _decisions.Object, TestLogger);
        }

        [Test]
        public void should_persist_overlap_and_promotion_then_select_manual_automatic_native_order()
        {
            var manager = new CommandQueueManager(_repository, null, null, TestLogger);
            var native = manager.Push(new AlbumSearchCommand(new List<int> { 82010, 82011 }));
            var conflict = manager.TryPushAlbumSearch(82011, true);
            conflict.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            conflict.CommandId.Should().Be(native.Id);
            var automatic = manager.TryPushAlbumSearch(82012);
            var promoted = manager.TryPushAlbumSearch(82013);
            automatic.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            promoted.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            var promotion = manager.TryPushAlbumSearch(82013, true);
            promotion.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            promotion.CommandId.Should().Be(promoted.CommandId);
            _repository.All().Should().HaveCount(3);
            var restored = new CommandQueueManager(_repository, null, null, TestLogger);
            restored.Handle(new ApplicationStartedEvent());
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            restored.Queue(cancellation.Token).First().Id.Should().Be(promoted.CommandId.Value);
            restored.Queue(cancellation.Token).First().Id.Should().Be(automatic.CommandId.Value);
            restored.Queue(cancellation.Token).First().Id.Should().Be(native.Id);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_deduplicate_running_command_and_dispatch_again_after_completion(bool manual)
        {
            var gate = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
            var executions = 0;
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).Returns(() =>
            {
                entered.TrySetResult();
                return gate.Task;
            });
            var factory = new Mock<IServiceFactory>();
            factory.Setup(s => s.Build(typeof(IExecute<AlbumSearchCommand>))).Returns(() =>
            {
                worker.TrySetResult(Thread.CurrentThread);
                return _handler;
            });
            var events = new Mock<IEventAggregator>();
            events.Setup(s => s.PublishEvent(It.IsAny<CommandExecutedEvent>())).Callback(() =>
            {
                if (Interlocked.Increment(ref executions) == 1)
                {
                    firstFinished.TrySetResult();
                }
                else
                {
                    secondFinished.TrySetResult();
                }
            });
            var original = new CommandQueueManager(_repository, factory.Object, null, TestLogger);
            var accepted = original.TryPushAlbumSearch(AlbumId, manual);
            accepted.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            var restored = new CommandQueueManager(_repository, factory.Object, null, TestLogger);
            restored.Handle(new ApplicationStartedEvent());
            var executor = new CommandExecutor(factory.Object, restored, events.Object, TestLogger);
            executor.Handle(new ApplicationStartedEvent());

            try
            {
                entered.Task.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
                _repository.Get(accepted.CommandId.Value).Status.Should().Be(CommandStatus.Started);
                var duplicate = restored.TryPushAlbumSearch(AlbumId, true);
                duplicate.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
                duplicate.CommandId.Should().Be(accepted.CommandId);
                ((AlbumSearchCommand)_repository.Get(accepted.CommandId.Value).Body).IsManualConditionalSearch.Should().Be(manual);
                _repository.All().Should().ContainSingle();
                _releases.Verify(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false), Times.Once());
                gate.TrySetResult(_processed);
                firstFinished.Task.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
                _repository.Get(accepted.CommandId.Value).Status.Should().Be(CommandStatus.Completed);

                var next = restored.TryPushAlbumSearch(AlbumId, manual);
                next.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
                next.CommandId.Should().NotBe(accepted.CommandId);
                secondFinished.Task.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
                _repository.Get(next.CommandId.Value).Status.Should().Be(CommandStatus.Completed);
                _repository.All().Should().HaveCount(2);
                _releases.Verify(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false), Times.Exactly(2));
                _decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Exactly(2));
            }
            finally
            {
                gate.TrySetResult(_processed);
                executor.Handle(new ApplicationShutdownRequested());
                if (worker.Task.IsCompletedSuccessfully)
                {
                    worker.Task.Result.Join(TimeSpan.FromSeconds(10)).Should().BeTrue();
                }
            }
        }

        [Test]
        public async Task should_release_reservation_after_cancelling_waiter_and_finishing_owner()
        {
            using var cancellation = new CancellationTokenSource();
            var gate = new TaskCompletionSource<ProcessedDecisions>(TaskCreationOptions.RunContinuationsAsynchronously);
            _decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>())).Returns(gate.Task);
            var owner = _handler.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { AlbumId }) { IsConditionalSearch = true });
            try
            {
                _releases.Verify(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false), Times.Once());
                var waiter = _handler.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { AlbumId }) { IsConditionalSearch = true, CoordinationCancellationToken = cancellation.Token });
                waiter.IsCompleted.Should().BeFalse();
                cancellation.Cancel();
                var action = () => waiter.WaitAsync(TimeSpan.FromSeconds(10));
                await action.Should().ThrowAsync<OperationCanceledException>();
                owner.IsCompleted.Should().BeFalse();
                _releases.Verify(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false), Times.Once());
            }
            finally
            {
                gate.TrySetResult(_processed);
                await owner.WaitAsync(TimeSpan.FromSeconds(10));
            }

            await _handler.ExecuteAlbumSearchAsync(new AlbumSearchCommand(new List<int> { AlbumId }) { IsConditionalSearch = true }).WaitAsync(TimeSpan.FromSeconds(10));
            _releases.Verify(s => s.AlbumSearch(AlbumId, false, It.IsAny<bool>(), false), Times.Exactly(2));
            _decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), Times.Exactly(2));
        }
    }
}
