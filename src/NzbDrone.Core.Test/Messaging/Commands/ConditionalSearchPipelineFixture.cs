using System;
using System.Collections.Generic;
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
    public class ConditionalSearchPipelineFixture : DbTest
    {
        [TestCase(true, false, true, true)]
        [TestCase(true, true, true, true)]
        [TestCase(true, true, false, false)]
        [TestCase(false, true, false, true)]
        public void should_execute_persisted_search_through_native_pipeline(bool conditional, bool manual, bool monitored, bool dispatch)
        {
            const int albumId = 81001;
            var album = new Album { Id = albumId, Monitored = monitored, Artist = new Artist { Id = 81002, Monitored = monitored } };
            var albumService = new Mock<IAlbumService>();
            albumService.Setup(s => s.GetAlbum(albumId)).Returns(album);
            var queue = new Mock<IQueueService>();
            queue.Setup(s => s.GetQueue()).Returns(new List<NzbDrone.Core.Queue.Queue>());
            var releases = new Mock<ISearchForReleases>();
            releases.Setup(s => s.AlbumSearch(albumId, false, It.IsAny<bool>(), false)).ReturnsAsync(new List<DownloadDecision>());
            var decisions = new Mock<IProcessDownloadDecisions>();
            decisions.Setup(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()))
                .ReturnsAsync(new ProcessedDecisions(new List<DownloadDecision>(), new List<DownloadDecision>(), new List<DownloadDecision>()));
            var handler = new AlbumSearchService(releases.Object, albumService.Object, Mock.Of<IAlbumCutoffService>(), queue.Object, decisions.Object, TestLogger);
            var factory = new Mock<IServiceFactory>();
            var worker = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
            factory.Setup(s => s.Build(typeof(IExecute<AlbumSearchCommand>))).Returns(() =>
            {
                worker.TrySetResult(Thread.CurrentThread);
                return handler;
            });
            var events = new Mock<IEventAggregator>();
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            events.Setup(s => s.PublishEvent(It.IsAny<CommandExecutedEvent>())).Callback(() => finished.TrySetResult());
            var repository = Mocker.Resolve<CommandRepository>();
            var original = new CommandQueueManager(repository, factory.Object, null, TestLogger);
            int commandId;

            if (conditional)
            {
                var result = original.TryPushAlbumSearch(albumId, manual);
                result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
                commandId = result.CommandId.Value;
            }
            else
            {
                commandId = original.Push(new AlbumSearchCommand(new List<int> { albumId }), CommandPriority.High, CommandTrigger.Manual).Id;
            }

            // Use a fresh manager to read the actual persisted command, not the original in-memory instance.
            var restored = new CommandQueueManager(repository, factory.Object, null, TestLogger);
            restored.Handle(new ApplicationStartedEvent());
            var executor = new CommandExecutor(factory.Object, restored, events.Object, TestLogger);
            executor.Handle(new ApplicationStartedEvent());

            try
            {
                finished.Task.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue("the native executor must finish the persisted command");
                var persisted = repository.Get(commandId);
                persisted.Status.Should().Be(CommandStatus.Completed);
                persisted.StartedAt.Should().NotBeNull();
                persisted.EndedAt.Should().NotBeNull();
                repository.All().Should().ContainSingle();
                releases.Verify(s => s.AlbumSearch(albumId, false, It.IsAny<bool>(), false), dispatch ? Times.Once() : Times.Never());
                decisions.Verify(s => s.ProcessDecisions(It.IsAny<List<DownloadDecision>>()), dispatch ? Times.Once() : Times.Never());
                if (!conditional)
                {
                    releases.Verify(s => s.AlbumSearch(albumId, false, true, false), Times.Once());
                }
            }
            finally
            {
                executor.Handle(new ApplicationShutdownRequested());
                if (worker.Task.IsCompletedSuccessfully)
                {
                    worker.Task.Result.Join(TimeSpan.FromSeconds(10)).Should().BeTrue("the observed executor worker must exit after shutdown");
                }
            }
        }
    }
}
