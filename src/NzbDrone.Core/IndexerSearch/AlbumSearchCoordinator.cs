using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NzbDrone.Core.IndexerSearch
{
    internal sealed class AlbumSearchCoordinator
    {
        private readonly object _gate = new object();
        private readonly List<(int[] AlbumIds, TaskCompletionSource Completion)> _requests = new List<(int[], TaskCompletionSource)>();

        public Task RunAsync(int albumId, Func<Task> operation, CancellationToken cancellationToken = default)
        {
            return RunManyAsync(new[] { albumId }, operation, cancellationToken);
        }

        public async Task RunManyAsync(IEnumerable<int> albumIds, Func<Task> operation, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(albumIds);
            ArgumentNullException.ThrowIfNull(operation);
            var ids = albumIds.Distinct().ToArray();

            if (ids.Length == 0)
            {
                throw new ArgumentException("At least one album is required", nameof(albumIds));
            }

            // Signal waiters asynchronously so releasing a reservation cannot run a waiting search inline.
            var owner = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = (AlbumIds: ids, Completion: owner);

            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _requests.Add(entry);
            }

            try
            {
                while (true)
                {
                    Task pending;

                    lock (_gate)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        // Wait for older overlapping requests, including those that are still waiting.
                        pending = _requests.TakeWhile(r => r.Completion != owner)
                            .Where(r => r.AlbumIds.Intersect(ids).Any())
                            .Select(r => r.Completion.Task).FirstOrDefault();
                    }

                    if (pending == null)
                    {
                        break;
                    }

                    await pending.WaitAsync(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();

                // The token guards admission. An admitted operation controls its own cancellation.
                await operation();
            }
            finally
            {
                lock (_gate)
                {
                    _requests.Remove(entry);
                }

                owner.SetResult();
            }
        }
    }
}
