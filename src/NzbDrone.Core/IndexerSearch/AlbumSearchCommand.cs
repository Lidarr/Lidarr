using System.Collections.Generic;
using System.Threading;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.IndexerSearch
{
    public class AlbumSearchCommand : Command
    {
        public List<int> AlbumIds { get; set; }
        public bool IsConditionalSearch { get; set; }
        public bool IsManualConditionalSearch { get; set; }

        internal CancellationToken CoordinationCancellationToken { get; set; }

        public override bool SendUpdatesToClient => true;

        public AlbumSearchCommand()
        {
        }

        public AlbumSearchCommand(List<int> albumIds)
        {
            AlbumIds = albumIds;
        }
    }
}
