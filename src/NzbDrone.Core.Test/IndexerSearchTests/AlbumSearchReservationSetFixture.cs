using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class AlbumSearchReservationSetFixture
    {
        private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

        [Test]
        public async Task should_hold_every_album_in_the_set()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => release.Task);
            var second = coordinator.RunAsync(1001, () => Task.CompletedTask);
            var third = coordinator.RunAsync(1002, () => Task.CompletedTask);

            try
            {
                second.IsCompleted.Should().BeFalse();
                third.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, second, third).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_allow_disjoint_sets_to_execute_concurrently()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => release.Task);

            try
            {
                await coordinator.RunManyAsync(new[] { 1003, 1004 }, () => Task.CompletedTask).WaitAsync(_timeout);
                first.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await first.WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_allow_disjoint_request_to_pass_waiting_set()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunAsync(1002, () => release.Task);
            var waiting = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => Task.CompletedTask);

            try
            {
                waiting.IsCompleted.Should().BeFalse();
                await coordinator.RunAsync(1003, () => Task.CompletedTask).WaitAsync(_timeout);
                waiting.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, waiting).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_serialize_overlapping_sets_with_reversed_order()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => release.Task);
            var second = coordinator.RunManyAsync(new[] { 1002, 1001 }, () => Task.CompletedTask);

            try
            {
                second.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, second).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_cancel_waiting_set_without_releasing_owner()
        {
            var coordinator = new AlbumSearchCoordinator();
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => release.Task);
            var waiting = coordinator.RunManyAsync(new[] { 1002, 1003 }, () => Task.CompletedTask, cancellation.Token);
            var third = coordinator.RunAsync(1001, () => Task.CompletedTask);

            try
            {
                cancellation.Cancel();
                var action = () => waiting.WaitAsync(_timeout);
                await action.Should().ThrowAsync<OperationCanceledException>();
                third.IsCompleted.Should().BeFalse();
                await coordinator.RunAsync(1003, () => Task.CompletedTask).WaitAsync(_timeout);
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, third).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_release_every_album_after_failure()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => release.Task);
            var second = coordinator.RunAsync(1001, () => Task.CompletedTask);
            var third = coordinator.RunAsync(1002, () => Task.CompletedTask);
            release.SetException(new InvalidOperationException("Synthetic failure"));

            var action = () => first;
            await action.Should().ThrowAsync<InvalidOperationException>();
            await Task.WhenAll(second, third).WaitAsync(_timeout);
        }

        [Test]
        public async Task should_treat_duplicate_album_ids_as_one_reservation()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunManyAsync(new[] { 1001, 1001 }, () => release.Task);
            var second = coordinator.RunAsync(1001, () => Task.CompletedTask);

            try
            {
                first.IsCompleted.Should().BeFalse();
                second.IsCompleted.Should().BeFalse();
            }
            finally
            {
                release.TrySetResult();
                await Task.WhenAll(first, second).WaitAsync(_timeout);
            }
        }

        [Test]
        public async Task should_reject_an_empty_set_without_running_the_operation()
        {
            var coordinator = new AlbumSearchCoordinator();
            var calls = 0;
            var operation = () =>
            {
                calls++;
                return Task.CompletedTask;
            };
            var action = () => coordinator.RunManyAsync(Array.Empty<int>(), operation);

            await action.Should().ThrowAsync<ArgumentException>();
            calls.Should().Be(0);
        }

        [Test]
        public async Task should_not_overtake_older_conflicting_waiter()
        {
            var coordinator = new AlbumSearchCoordinator();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var olderEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var olderRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunAsync(1002, () => release.Task);
            var older = coordinator.RunManyAsync(new[] { 1001, 1002 }, () =>
            {
                olderEntered.SetResult();
                return olderRelease.Task;
            });
            var newer = coordinator.RunAsync(1001, () => Task.CompletedTask);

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
            var coordinator = new AlbumSearchCoordinator();
            using var cancellation = new CancellationTokenSource();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = coordinator.RunAsync(1002, () => release.Task);
            var older = coordinator.RunManyAsync(new[] { 1001, 1002 }, () => Task.CompletedTask, cancellation.Token);
            var newer = coordinator.RunAsync(1001, () => Task.CompletedTask);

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
