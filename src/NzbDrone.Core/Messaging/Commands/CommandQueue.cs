using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NzbDrone.Core.IndexerSearch;

namespace NzbDrone.Core.Messaging.Commands
{
    public class CommandQueue : IEnumerable
    {
        private const int CONDITIONAL_SEARCH_BURST_LIMIT = 3;

        private readonly object _mutex = new object();
        private readonly List<CommandModel> _items;
        private int _conditionalBurst;

        public CommandQueue()
        {
            _items = new List<CommandModel>();
        }

        public int Count => _items.Count;

        public void Add(CommandModel item)
        {
            lock (_mutex)
            {
                _items.Add(item);

                Monitor.PulseAll(_mutex);
            }
        }

        public IEnumerator<CommandModel> GetEnumerator()
        {
            List<CommandModel> copy = null;

            lock (_mutex)
            {
                copy = new List<CommandModel>(_items);
            }

            return copy.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public List<CommandModel> All()
        {
            List<CommandModel> rval = null;

            lock (_mutex)
            {
                rval = _items;
            }

            return rval;
        }

        public CommandModel Find(int id)
        {
            return All().FirstOrDefault(q => q.Id == id);
        }

        public void RemoveMany(IEnumerable<CommandModel> commands)
        {
            lock (_mutex)
            {
                foreach (var command in commands)
                {
                    _items.Remove(command);
                }

                Monitor.PulseAll(_mutex);
            }
        }

        public bool RemoveIfQueued(int id)
        {
            var rval = false;

            lock (_mutex)
            {
                var command = _items.FirstOrDefault(q => q.Id == id);

                if (command?.Status == CommandStatus.Queued)
                {
                    _items.Remove(command);
                    rval = true;

                    Monitor.PulseAll(_mutex);
                }
            }

            return rval;
        }

        public List<CommandModel> QueuedOrStarted()
        {
            return All().Where(q => q.Status == CommandStatus.Queued || q.Status == CommandStatus.Started)
                        .ToList();
        }

        public IEnumerable<CommandModel> GetConsumingEnumerable()
        {
            return GetConsumingEnumerable(CancellationToken.None);
        }

        public IEnumerable<CommandModel> GetConsumingEnumerable(CancellationToken cancellationToken)
        {
            cancellationToken.Register(PulseAllConsumers);

            while (!cancellationToken.IsCancellationRequested)
            {
                CommandModel command = null;

                lock (_mutex)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (!TryGet(out command))
                    {
                        Monitor.Wait(_mutex);
                        continue;
                    }
                }

                if (command != null)
                {
                    yield return command;
                }
            }
        }

        public void PulseAllConsumers()
        {
            // Signal all consumers to reevaluate cancellation token
            lock (_mutex)
            {
                Monitor.PulseAll(_mutex);
            }
        }

        private static bool IsSearch(CommandModel command)
        {
            return command.Body is AlbumSearchCommand or MissingAlbumSearchCommand or CutoffUnmetAlbumSearchCommand or ArtistSearchCommand;
        }

        private static bool IsConditional(CommandModel command)
        {
            return command.Body is AlbumSearchCommand search && search.IsConditionalSearch;
        }

        private CommandModel SelectNext(IEnumerable<CommandModel> candidates)
        {
            var ordered = candidates.OrderByDescending(c => c.Priority).ThenBy(c => c.QueuedAt).ToList();
            var first = ordered.FirstOrDefault();
            if (first == null)
            {
                return null;
            }

            var searches = ordered.TakeWhile(c => c.Priority == first.Priority && IsSearch(c) && !c.Body.IsExclusive).ToList();
            if (!searches.Any(IsConditional))
            {
                return first;
            }

            var native = searches.FirstOrDefault(c => !IsConditional(c));
            if (native != null && _conditionalBurst >= CONDITIONAL_SEARCH_BURST_LIMIT)
            {
                return native;
            }

            return searches.Where(IsConditional)
                .OrderByDescending(c => ((AlbumSearchCommand)c.Body).IsManualConditionalSearch)
                .First();
        }

        internal bool TryPromoteConditionalSearch(CommandModel command, Action<CommandModel> persist)
        {
            lock (_mutex)
            {
                if (!_items.Contains(command) || command.Status != CommandStatus.Queued ||
                    command.Body is not AlbumSearchCommand search || !search.IsConditionalSearch || search.IsManualConditionalSearch)
                {
                    return false;
                }

                search.IsManualConditionalSearch = true;
                try
                {
                    persist(command);
                }
                catch
                {
                    search.IsManualConditionalSearch = false;
                    throw;
                }

                Monitor.PulseAll(_mutex);
                return true;
            }
        }

        public bool TryGet(out CommandModel item)
        {
            var rval = true;
            item = default(CommandModel);

            lock (_mutex)
            {
                if (_items.Count == 0)
                {
                    rval = false;
                }
                else
                {
                    var startedCommands = _items.Where(c => c.Status == CommandStatus.Started)
                                                .ToList();

                    var exclusiveTypes = startedCommands.Where(x => x.Body.IsTypeExclusive)
                        .Select(x => x.Body.Name)
                        .ToList();

                    var queuedCommands = _items.Where(c => c.Status == CommandStatus.Queued);

                    if (startedCommands.Any(x => x.Body.RequiresDiskAccess))
                    {
                        queuedCommands = queuedCommands.Where(c => !c.Body.RequiresDiskAccess);
                    }

                    if (startedCommands.Any(x => x.Body.IsTypeExclusive))
                    {
                        queuedCommands = queuedCommands.Where(c => !exclusiveTypes.Any(x => x == c.Body.Name));
                    }

                    if (startedCommands.Any(x => x.Body.IsLongRunning))
                    {
                        queuedCommands = queuedCommands.Where(c => c.Status == CommandStatus.Queued && !c.Body.IsExclusive);
                    }

                    var localItem = SelectNext(queuedCommands);

                    // Nothing queued that meets the requirements
                    if (localItem == null)
                    {
                        rval = false;
                    }

                    // If any executing command is exclusive don't want return another command until it completes.
                    else if (startedCommands.Any(c => c.Body.IsExclusive))
                    {
                        rval = false;
                    }

                    // If the next command to execute is exclusive wait for executing commands to complete.
                    // This will prevent other tasks from starting so the exclusive task executes in the order it should.
                    else if (localItem.Body.IsExclusive && startedCommands.Any())
                    {
                        rval = false;
                    }

                    // A command ready to execute
                    else
                    {
                        localItem.StartedAt = DateTime.UtcNow;
                        localItem.Status = CommandStatus.Started;

                        if (IsConditional(localItem))
                        {
                            _conditionalBurst = Math.Min(CONDITIONAL_SEARCH_BURST_LIMIT, _conditionalBurst + 1);
                        }
                        else if (IsSearch(localItem))
                        {
                            _conditionalBurst = 0;
                        }

                        item = localItem;
                    }
                }
            }

            return rval;
        }
    }
}
