using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NzbDrone.Core.IndexerSearch
{
    internal sealed class ArtistSearchScope
    {
        private readonly object _gate = new object();
        private readonly List<(int ArtistId, bool ArtistWide, TaskCompletionSource Completion)> _requests = new List<(int, bool, TaskCompletionSource)>();

        internal static ArtistSearchScope Shared { get; } = new ArtistSearchScope();

        public async Task RunAsync(int artistId, bool artistWide, Func<Task> operation, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(operation);
            var owner = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = (ArtistId: artistId, ArtistWide: artistWide, Completion: owner);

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
                        pending = _requests.TakeWhile(a => a.Completion != owner)

                            // An unresolved artist may overlap any artist-wide search.
                            .Where(a => (artistWide || a.ArtistWide) &&
                                (artistId <= 0 || a.ArtistId <= 0 || a.ArtistId == artistId))
                            .Select(a => a.Completion.Task).FirstOrDefault();
                    }

                    if (pending == null)
                    {
                        break;
                    }

                    // Cancelling this waiter leaves the earlier request and its completion signal alone.
                    await pending.WaitAsync(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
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
