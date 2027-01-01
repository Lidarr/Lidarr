using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class ConditionalSearchPersistenceFixture : DbTest
    {
        private CommandRepository _repository;
        private CommandQueueManager _manager;

        [SetUp]
        public void Setup()
        {
            _repository = Mocker.Resolve<CommandRepository>();
            _manager = NewManager();
        }

        private CommandQueueManager NewManager()
        {
            return new CommandQueueManager(_repository, null, null, TestLogger);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_persist_conditional_request_origin(bool manual)
        {
            var result = _manager.TryPushAlbumSearch(1001, manual);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            var persisted = _repository.Get(result.CommandId.Value);
            persisted.Status.Should().Be(CommandStatus.Queued);
            var body = (AlbumSearchCommand)persisted.Body;
            body.AlbumIds.Should().Equal(1001);
            body.IsConditionalSearch.Should().BeTrue();
            body.IsManualConditionalSearch.Should().Be(manual);
        }

        [Test]
        public void should_persist_promotion_without_inserting_duplicate()
        {
            var first = _manager.TryPushAlbumSearch(1001);
            var second = _manager.TryPushAlbumSearch(1001, true);

            second.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            second.CommandId.Should().Be(first.CommandId);
            _repository.All().Should().ContainSingle();
            var persisted = _repository.Get(first.CommandId.Value);
            ((AlbumSearchCommand)persisted.Body).IsManualConditionalSearch.Should().BeTrue();
            persisted.Status.Should().Be(CommandStatus.Queued);
        }

        [Test]
        public void should_restore_promoted_request_and_prefer_it_to_automatic_request()
        {
            var automatic = _manager.TryPushAlbumSearch(1001);
            var promoted = _manager.TryPushAlbumSearch(1002);
            _manager.TryPushAlbumSearch(1002, true);

            var restored = NewManager();
            restored.Handle(new ApplicationStartedEvent());
            restored.All().Should().HaveCount(2);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var next = restored.Queue(cancellation.Token).First();
            next.Id.Should().Be(promoted.CommandId.Value);
            ((AlbumSearchCommand)next.Body).IsManualConditionalSearch.Should().BeTrue();
            restored.Get(automatic.CommandId.Value).Status.Should().Be(CommandStatus.Queued);
        }

        [Test]
        public void should_orphan_started_commands_without_requeueing_them()
        {
            var first = _manager.TryPushAlbumSearch(1001, true);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var started = _manager.Queue(cancellation.Token).First();
            started.Id.Should().Be(first.CommandId.Value);
            _manager.Start(started);
            var queued = _manager.Push(new AlbumSearchCommand(new List<int> { 1002 }));

            var restored = NewManager();
            restored.Handle(new ApplicationStartedEvent());
            _repository.Get(started.Id).Status.Should().Be(CommandStatus.Orphaned);
            restored.All().Should().ContainSingle().Which.Id.Should().Be(queued.Id);
            ((AlbumSearchCommand)restored.All().Single().Body).IsConditionalSearch.Should().BeFalse();
        }
    }
}
