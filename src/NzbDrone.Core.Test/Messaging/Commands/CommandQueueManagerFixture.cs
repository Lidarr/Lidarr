using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandQueueManagerFixture : CoreTest<CommandQueueManager>
    {
        [SetUp]
        public void Setup()
        {
            var id = 0;
            var commands = new List<CommandModel>();

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Insert(It.IsAny<CommandModel>()))
                  .Returns<CommandModel>(c =>
                  {
                      c.Id = id + 1;
                      commands.Add(c);
                      id++;

                      return c;
                  });

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Get(It.IsAny<int>()))
                  .Returns<int>(c =>
                  {
                      return commands.SingleOrDefault(e => e.Id == c);
                  });
        }

        [Test]
        public void should_not_remove_commands_for_five_minutes_after_they_end()
        {
            var command = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());

            // Start the command to mimic CommandQueue's behaviour
            command.StartedAt = DateTime.Now;
            command.Status = CommandStatus.Started;

            Subject.Start(command);
            Subject.Complete(command, "All done");
            Subject.CleanCommands();

            Subject.Get(command.Id).Should().NotBeNull();

            Mocker.GetMock<ICommandRepository>()
                  .Verify(v => v.Get(It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_accept_conditional_search_when_no_conflict_exists()
        {
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            result.CommandId.Should().NotBeNull();
            var command = Subject.All().Single();
            command.Id.Should().Be(result.CommandId.Value);
            command.Status.Should().Be(CommandStatus.Queued);
            ((AlbumSearchCommand)command.Body).AlbumIds.Should().Equal(1001);
        }

        [Test]
        public void should_return_existing_single_album_command()
        {
            var existing = Subject.Push(new AlbumSearchCommand(new List<int> { 1001 }));
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_return_existing_started_single_album_command()
        {
            var existing = Subject.Push(new AlbumSearchCommand(new List<int> { 1001 }));
            existing.Status = CommandStatus.Started;
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_reject_conditional_search_overlapping_album_list()
        {
            var existing = Subject.Push(new AlbumSearchCommand(new List<int> { 1001, 1002 }));
            var result = Subject.TryPushAlbumSearch(1002);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_accept_conditional_search_for_unrelated_album()
        {
            Subject.Push(new AlbumSearchCommand(new List<int> { 1001, 1002 }));
            var result = Subject.TryPushAlbumSearch(1003);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            Subject.All().Should().HaveCount(2);
        }

        [Test]
        public void should_reject_conditional_search_during_missing_search()
        {
            var existing = Subject.Push(new MissingAlbumSearchCommand());
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_reject_conditional_search_during_cutoff_search()
        {
            var existing = Subject.Push(new CutoffUnmetAlbumSearchCommand());
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_reject_conditional_search_during_artist_search()
        {
            var existing = Subject.Push(new ArtistSearchCommand { ArtistId = 42 });
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            result.CommandId.Should().Be(existing.Id);
            Subject.All().Should().ContainSingle();
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void should_reject_invalid_conditional_album_id(int albumId)
        {
            var result = Subject.TryPushAlbumSearch(albumId);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Invalid);
            result.CommandId.Should().BeNull();
            Subject.All().Should().BeEmpty();
        }

        [Test]
        public async Task should_admit_only_one_of_two_concurrent_conditional_requests()
        {
            var manager = Subject;
            var first = Task.Run(() => manager.TryPushAlbumSearch(1001));
            var second = Task.Run(() => manager.TryPushAlbumSearch(1001));
            var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

            results.Count(r => r.Status == ConditionalAlbumSearchStatus.Accepted).Should().Be(1);
            results.Count(r => r.Status == ConditionalAlbumSearchStatus.Existing).Should().Be(1);
            results[0].CommandId.Should().Be(results[1].CommandId);
            manager.All().Should().ContainSingle();
        }

        [Test]
        public void should_allow_new_conditional_request_after_previous_command_completed()
        {
            var previous = Subject.Push(new AlbumSearchCommand(new List<int> { 1001 }));
            previous.Status = CommandStatus.Completed;
            var result = Subject.TryPushAlbumSearch(1001);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            result.CommandId.Should().NotBe(previous.Id);
            Subject.All().Should().HaveCount(2);
        }

        [Test]
        public void should_preserve_native_admission_after_conditional_request()
        {
            var first = Subject.TryPushAlbumSearch(1001);
            var second = Subject.Push(new AlbumSearchCommand(new List<int> { 1001, 1002 }));

            first.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            first.CommandId.Should().NotBe(second.Id);
            Subject.All().Should().HaveCount(2);
        }

        [Test]
        public void should_mark_new_conditional_command()
        {
            var result = Subject.TryPushAlbumSearch(1001);
            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            ((AlbumSearchCommand)Subject.All().Single().Body).IsConditionalSearch.Should().BeTrue();
        }

        [Test]
        public void should_not_merge_native_manual_request_into_conditional_command()
        {
            var first = Subject.TryPushAlbumSearch(1001);
            var second = Subject.Push(new AlbumSearchCommand(new List<int> { 1001 }), trigger: CommandTrigger.Manual);

            second.Id.Should().NotBe(first.CommandId.Value);
            ((AlbumSearchCommand)second.Body).IsConditionalSearch.Should().BeFalse();
            Subject.All().Should().HaveCount(2);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_preserve_conditional_request_origin(bool manualRequest)
        {
            var result = Subject.TryPushAlbumSearch(1001, manualRequest);
            result.Status.Should().Be(ConditionalAlbumSearchStatus.Accepted);
            var command = Subject.All().Single();
            var search = (AlbumSearchCommand)command.Body;
            search.IsConditionalSearch.Should().BeTrue();
            search.IsManualConditionalSearch.Should().Be(manualRequest);
            command.Trigger.Should().Be(CommandTrigger.Unspecified);
        }

        [Test]
        public void should_promote_queued_automatic_search_without_creating_another_command()
        {
            var first = Subject.TryPushAlbumSearch(1001);
            var second = Subject.TryPushAlbumSearch(1001, true);

            second.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            second.CommandId.Should().Be(first.CommandId);
            var command = Subject.All().Single();
            ((AlbumSearchCommand)command.Body).IsManualConditionalSearch.Should().BeTrue();
            Mocker.GetMock<ICommandRepository>().Verify(v => v.SetFields(command, It.IsAny<System.Linq.Expressions.Expression<Func<CommandModel, object>>[]>()), Times.Once());
        }

        [Test]
        public void should_not_demote_manual_search_for_automatic_request()
        {
            var first = Subject.TryPushAlbumSearch(1001, true);
            var second = Subject.TryPushAlbumSearch(1001);

            second.CommandId.Should().Be(first.CommandId);
            ((AlbumSearchCommand)Subject.All().Single().Body).IsManualConditionalSearch.Should().BeTrue();
        }

        [Test]
        public void should_not_promote_started_automatic_search()
        {
            var first = Subject.TryPushAlbumSearch(1001);
            var command = Subject.All().Single();
            command.Status = CommandStatus.Started;
            var second = Subject.TryPushAlbumSearch(1001, true);

            second.CommandId.Should().Be(first.CommandId);
            ((AlbumSearchCommand)command.Body).IsManualConditionalSearch.Should().BeFalse();
        }

        [Test]
        public void should_not_convert_existing_native_search_to_conditional_search()
        {
            var command = Subject.Push(new AlbumSearchCommand(new List<int> { 1001 }));
            var result = Subject.TryPushAlbumSearch(1001, true);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Existing);
            result.CommandId.Should().Be(command.Id);
            ((AlbumSearchCommand)command.Body).IsConditionalSearch.Should().BeFalse();
            ((AlbumSearchCommand)command.Body).IsManualConditionalSearch.Should().BeFalse();
        }

        [Test]
        public void should_defer_manual_conditional_search_for_overlapping_native_bulk_search()
        {
            var command = Subject.Push(new MissingAlbumSearchCommand());
            var result = Subject.TryPushAlbumSearch(1001, true);

            result.Status.Should().Be(ConditionalAlbumSearchStatus.Conflict);
            result.CommandId.Should().Be(command.Id);
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public void should_restore_in_memory_origin_when_promotion_persistence_fails()
        {
            Subject.TryPushAlbumSearch(1001);
            var command = Subject.All().Single();
            Mocker.GetMock<ICommandRepository>()
                .Setup(v => v.SetFields(command, It.IsAny<System.Linq.Expressions.Expression<Func<CommandModel, object>>[]>()))
                .Throws(new InvalidOperationException("Synthetic persistence failure"));

            Action promote = () => Subject.TryPushAlbumSearch(1001, true);
            promote.Should().Throw<InvalidOperationException>();
            ((AlbumSearchCommand)command.Body).IsManualConditionalSearch.Should().BeFalse();
            Subject.All().Should().ContainSingle();
        }

        [Test]
        public async Task should_preserve_manual_origin_after_concurrent_requests()
        {
            var manager = Subject;
            var automatic = Task.Run(() => manager.TryPushAlbumSearch(1001));
            var manual = Task.Run(() => manager.TryPushAlbumSearch(1001, true));
            var results = await Task.WhenAll(automatic, manual).WaitAsync(TimeSpan.FromSeconds(10));

            results[0].CommandId.Should().Be(results[1].CommandId);
            ((AlbumSearchCommand)manager.All().Single().Body).IsManualConditionalSearch.Should().BeTrue();
        }
    }
}
