using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.IndexerSearch
{
    public class ArtistSearchService : IExecute<ArtistSearchCommand>
    {
        private readonly ISearchForReleases _releaseSearchService;
        private readonly IProcessDownloadDecisions _processDownloadDecisions;
        private readonly Logger _logger;

        public ArtistSearchService(ISearchForReleases nzbSearchService,
            IProcessDownloadDecisions processDownloadDecisions,
            Logger logger)
        {
            _releaseSearchService = nzbSearchService;
            _processDownloadDecisions = processDownloadDecisions;
            _logger = logger;
        }

        public void Execute(ArtistSearchCommand message)
        {
            ExecuteArtistSearchAsync(message).GetAwaiter().GetResult();
        }

        internal Task ExecuteArtistSearchAsync(ArtistSearchCommand message)
        {
            var operation = async () =>
            {
                var decisions = await _releaseSearchService.ArtistSearch(message.ArtistId, false, message.Trigger == CommandTrigger.Manual, false);
                var processed = await _processDownloadDecisions.ProcessDecisions(decisions);

                _logger.ProgressInfo("Artist search completed. {0} reports downloaded.", processed.Grabbed.Count);
            };
            return ArtistSearchScope.Shared.RunAsync(message.ArtistId, true, operation);
        }
    }
}
