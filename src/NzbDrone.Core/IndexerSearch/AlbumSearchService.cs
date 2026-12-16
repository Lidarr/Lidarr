using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Music;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.IndexerSearch
{
    internal class AlbumSearchService : IExecute<AlbumSearchCommand>,
                               IExecute<MissingAlbumSearchCommand>,
                               IExecute<CutoffUnmetAlbumSearchCommand>
    {
        private static readonly AlbumSearchCoordinator _searchCoordinator = new AlbumSearchCoordinator();

        private readonly ISearchForReleases _releaseSearchService;
        private readonly IAlbumService _albumService;
        private readonly IAlbumCutoffService _albumCutoffService;
        private readonly IQueueService _queueService;
        private readonly IProcessDownloadDecisions _processDownloadDecisions;
        private readonly Logger _logger;

        public AlbumSearchService(ISearchForReleases nzbSearchService,
            IAlbumService albumService,
            IAlbumCutoffService albumCutoffService,
            IQueueService queueService,
            IProcessDownloadDecisions processDownloadDecisions,
            Logger logger)
        {
            _releaseSearchService = nzbSearchService;
            _albumService = albumService;
            _albumCutoffService = albumCutoffService;
            _queueService = queueService;
            _processDownloadDecisions = processDownloadDecisions;
            _logger = logger;
        }

        private async Task SearchForBulkAlbums(List<Album> albums, bool userInvokedSearch)
        {
            _logger.ProgressInfo("Performing missing search for {0} albums", albums.Count);
            var downloadedCount = 0;

            foreach (var album in albums.OrderBy(a => a.LastSearchTime ?? DateTime.MinValue))
            {
                var operation = async () =>
                {
                    List<DownloadDecision> decisions;

                    try
                    {
                        decisions = await _releaseSearchService.AlbumSearch(album.Id, false, userInvokedSearch, false);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(ex, "Unable to search for album: [{0}]", album);
                        return;
                    }

                    var processed = await _processDownloadDecisions.ProcessDecisions(decisions);
                    downloadedCount += processed.Grabbed.Count;
                };
                await RunWithArtistScopeAsync(album.Id, operation);
            }

            _logger.ProgressInfo("Completed search for {0} albums. {1} reports downloaded.", albums.Count, downloadedCount);
        }

        public void Execute(AlbumSearchCommand message)
        {
            ExecuteAlbumSearchAsync(message).GetAwaiter().GetResult();
        }

        internal async Task ExecuteAlbumSearchAsync(AlbumSearchCommand message)
        {
            var cancellationToken = message.IsConditionalSearch ? message.CoordinationCancellationToken : CancellationToken.None;
            cancellationToken.ThrowIfCancellationRequested();
            if (message.IsConditionalSearch && (message.AlbumIds == null || message.AlbumIds.Count != 1 || message.AlbumIds[0] <= 0))
            {
                _logger.ProgressInfo("Conditional album search skipped: invalid album selection.");
                return;
            }

            foreach (var albumId in message.AlbumIds)
            {
                var operation = async () =>
                {
                    if (message.IsConditionalSearch && !IsConditionalSearchEligible(albumId))
                    {
                        _logger.ProgressInfo("Conditional album search skipped: album {0} is no longer eligible or queue state is unknown.", albumId);
                        return;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    var decisions = await _releaseSearchService.AlbumSearch(albumId, false, message.Trigger == CommandTrigger.Manual, false);
                    var processed = await _processDownloadDecisions.ProcessDecisions(decisions);

                    _logger.ProgressInfo("Album search completed. {0} reports downloaded.", processed.Grabbed.Count);
                };
                await RunWithArtistScopeAsync(albumId, operation, cancellationToken);
            }
        }

        private Task RunWithArtistScopeAsync(int albumId, Func<Task> operation, CancellationToken cancellationToken = default)
        {
            var scopedOperation = async () =>
            {
                var artistId = 0;

                try
                {
                    artistId = _albumService.GetAlbum(albumId)?.ArtistId ?? 0;
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to resolve artist for coordination of album {0}", albumId);
                }

                await ArtistSearchScope.Shared.RunAsync(artistId, false, operation, cancellationToken);
            };
            return _searchCoordinator.RunAsync(albumId, scopedOperation, cancellationToken);
        }

        private bool IsConditionalSearchEligible(int albumId)
        {
            Album album;

            try
            {
                album = _albumService.GetAlbum(albumId);
            }
            catch (ModelNotFoundException)
            {
                return false;
            }

            if (album == null || album.Id != albumId || !album.Monitored || album.Artist?.Value?.Monitored != true)
            {
                return false;
            }

            var queue = _queueService.GetQueue();
            return queue != null && !queue.Any(item => item == null || item.Album == null || item.Album.Id == albumId);
        }

        public void Execute(MissingAlbumSearchCommand message)
        {
            ExecuteMissingAlbumSearchAsync(message).GetAwaiter().GetResult();
        }

        internal Task ExecuteMissingAlbumSearchAsync(MissingAlbumSearchCommand message)
        {
            List<Album> albums;

            if (message.ArtistId.HasValue)
            {
                var artistId = message.ArtistId.Value;

                var pagingSpec = new PagingSpec<Album>
                {
                    Page = 1,
                    PageSize = 100000,
                    SortDirection = SortDirection.Ascending,
                    SortKey = "Id"
                };

                pagingSpec.FilterExpressions.Add(v => v.Monitored == true && v.Artist.Value.Monitored == true);

                albums = _albumService.AlbumsWithoutFiles(pagingSpec).Records.Where(e => e.ArtistId.Equals(artistId)).ToList();
            }
            else
            {
                var pagingSpec = new PagingSpec<Album>
                {
                    Page = 1,
                    PageSize = 100000,
                    SortDirection = SortDirection.Ascending,
                    SortKey = "Id"
                };

                pagingSpec.FilterExpressions.Add(v => v.Monitored == true && v.Artist.Value.Monitored == true);

                albums = _albumService.AlbumsWithoutFiles(pagingSpec).Records.ToList();
            }

            var queue = _queueService.GetQueue().Where(q => q.Album != null).Select(q => q.Album.Id);
            var missing = albums.Where(e => !queue.Contains(e.Id)).ToList();

            return SearchForBulkAlbums(missing, message.Trigger == CommandTrigger.Manual);
        }

        public void Execute(CutoffUnmetAlbumSearchCommand message)
        {
            var pagingSpec = new PagingSpec<Album>
            {
                Page = 1,
                PageSize = 100000,
                SortDirection = SortDirection.Ascending,
                SortKey = "Id"
            };

            pagingSpec.FilterExpressions.Add(v => v.Monitored == true && v.Artist.Value.Monitored == true);

            var albums = _albumCutoffService.AlbumsWhereCutoffUnmet(pagingSpec).Records.ToList();
            var queue = _queueService.GetQueue().Where(q => q.Album != null).Select(q => q.Album.Id);
            var cutoffUnmet = albums.Where(e => !queue.Contains(e.Id)).ToList();

            SearchForBulkAlbums(cutoffUnmet, message.Trigger == CommandTrigger.Manual).GetAwaiter().GetResult();
        }
    }
}
