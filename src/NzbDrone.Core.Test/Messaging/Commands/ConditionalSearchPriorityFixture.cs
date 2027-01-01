using System;
using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class ConditionalSearchPriorityFixture
    {
        private static CommandModel Search(int id, bool conditional = false, bool manual = false, CommandPriority priority = CommandPriority.Normal)
        {
            return new CommandModel
            {
                Id = id,
                Body = new AlbumSearchCommand(new List<int> { id })
                {
                    IsConditionalSearch = conditional,
                    IsManualConditionalSearch = conditional && manual
                },
                Trigger = manual && !conditional ? CommandTrigger.Manual : CommandTrigger.Unspecified,
                Priority = priority,
                QueuedAt = new DateTime(2020, 1, 1).AddSeconds(id),
                Status = CommandStatus.Queued
            };
        }

        private static CommandModel Take(CommandQueue queue)
        {
            queue.TryGet(out var item).Should().BeTrue();
            return item;
        }

        [Test]
        public void should_prefer_manual_then_automatic_conditional_search()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1));
            queue.Add(Search(2, false, true));
            queue.Add(Search(3, true));
            queue.Add(Search(4, true, true));
            Take(queue).Id.Should().Be(4);
            Take(queue).Id.Should().Be(3);
            Take(queue).Id.Should().Be(1);
            Take(queue).Id.Should().Be(2);
        }

        [Test]
        public void should_preserve_native_order_without_conditional_search()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1));
            queue.Add(Search(2, false, true));
            Take(queue).Id.Should().Be(1);
            Take(queue).Id.Should().Be(2);
        }

        [Test]
        public void should_select_higher_priority_native_search_before_manual_conditional_search()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1, conditional: true, manual: true));
            queue.Add(Search(2, priority: CommandPriority.High));

            Take(queue).Id.Should().Be(2);
            Take(queue).Id.Should().Be(1);
        }

        [Test]
        public void should_select_higher_priority_conditional_search_before_native_search_after_burst_limit()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1, priority: CommandPriority.Low));
            for (var id = 2; id <= 5; id++)
            {
                queue.Add(Search(id, conditional: true));
            }

            Take(queue).Id.Should().Be(2);
            Take(queue).Id.Should().Be(3);
            Take(queue).Id.Should().Be(4);
            Take(queue).Id.Should().Be(5);
            Take(queue).Id.Should().Be(1);
        }

        [TestCase(CommandPriority.Normal)]
        [TestCase(CommandPriority.High)]
        public void should_allow_equal_priority_native_search_after_three_conditional_selections(CommandPriority priority)
        {
            var queue = new CommandQueue();
            queue.Add(Search(1, priority: priority));
            for (var id = 2; id <= 6; id++)
            {
                queue.Add(Search(id, conditional: true, manual: true, priority: priority));
            }

            Take(queue).Id.Should().Be(2);
            Take(queue).Id.Should().Be(3);
            Take(queue).Id.Should().Be(4);
            Take(queue).Id.Should().Be(1);
            Take(queue).Id.Should().Be(5);
        }

        [Test]
        public void should_not_overtake_non_search_command()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1));
            queue.Add(new CommandModel
            {
                Id = 2,
                Body = new NonSearchCommand(),
                Priority = CommandPriority.Normal,
                QueuedAt = new DateTime(2020, 1, 1).AddSeconds(2),
                Status = CommandStatus.Queued
            });
            queue.Add(Search(3, true, true));
            Take(queue).Id.Should().Be(1);
            Take(queue).Id.Should().Be(2);
            Take(queue).Id.Should().Be(3);
        }

        [Test]
        public void should_not_interrupt_started_search()
        {
            var queue = new CommandQueue();
            var first = Search(1);
            queue.Add(first);
            Take(queue).Should().BeSameAs(first);
            queue.Add(Search(2, true, true));
            Take(queue).Id.Should().Be(2);
            first.Status.Should().Be(CommandStatus.Started);
        }

        [Test]
        public void should_preserve_exclusive_command_barrier()
        {
            var queue = new CommandQueue();
            queue.Add(Search(1));
            Take(queue);
            queue.Add(new CommandModel
            {
                Id = 2,
                Body = new ExclusiveCommand(),
                Priority = CommandPriority.Normal,
                QueuedAt = new DateTime(2020, 1, 1).AddSeconds(2),
                Status = CommandStatus.Queued
            });
            queue.Add(Search(3, true, true));
            queue.TryGet(out _).Should().BeFalse();
        }

        private class NonSearchCommand : Command
        {
        }

        private class ExclusiveCommand : Command
        {
            public override bool IsExclusive => true;
        }
    }
}
