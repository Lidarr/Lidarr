using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Music;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using TagLib;

namespace NzbDrone.Core.MediaFiles
{
    public interface IAudioTagService
    {
        ParsedTrackInfo ReadTags(string file);
        void WriteTags(TrackFile trackfile, bool newDownload, bool force = false);
        void SyncTags(List<Track> tracks);
        void RemoveMusicBrainzTags(IEnumerable<Album> album);
        void RemoveMusicBrainzTags(IEnumerable<AlbumRelease> albumRelease);
        void RemoveMusicBrainzTags(IEnumerable<Track> tracks);
        void RemoveMusicBrainzTags(TrackFile trackfile);
        List<RetagTrackFilePreview> GetRetagPreviewsByArtist(int artistId);
        List<RetagTrackFilePreview> GetRetagPreviewsByAlbum(int artistId);
    }

    public class AudioTagService : IAudioTagService,
        IExecute<RetagArtistCommand>,
        IExecute<RetagFilesCommand>
    {
        private readonly IConfigService _configService;
        private readonly IMediaFileService _mediaFileService;
        private readonly IDiskProvider _diskProvider;
        private readonly IRootFolderWatchingService _rootFolderWatchingService;
        private readonly IArtistService _artistService;
        private readonly IMapCoversToLocal _mediaCoverService;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;

        public AudioTagService(IConfigService configService,
                               IMediaFileService mediaFileService,
                               IDiskProvider diskProvider,
                               IRootFolderWatchingService rootFolderWatchingService,
                               IArtistService artistService,
                               IMapCoversToLocal mediaCoverService,
                               IEventAggregator eventAggregator,
                               Logger logger)
        {
            _configService = configService;
            _mediaFileService = mediaFileService;
            _diskProvider = diskProvider;
            _rootFolderWatchingService = rootFolderWatchingService;
            _artistService = artistService;
            _mediaCoverService = mediaCoverService;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public AudioTag ReadAudioTag(string path)
        {
            return new AudioTag(path);
        }

        public ParsedTrackInfo ReadTags(string path)
        {
            return new AudioTag(path);
        }

        public AudioTag GetTrackMetadata(TrackFile trackfile)
        {
            try
            {
                if (trackfile.Tracks?.Value == null || !trackfile.Tracks.Value.Any())
                {
                    throw new InvalidOperationException("Unable to write tags: Track information is missing from the database");
                }

                var track = trackfile.Tracks.Value[0];

                if (track.AlbumRelease?.Value == null)
                {
                    throw new InvalidOperationException("Unable to write tags: Album release information is missing from the database");
                }

                var release = track.AlbumRelease.Value;

                if (release.Album?.Value == null)
                {
                    throw new InvalidOperationException("Unable to write tags: Album information is missing from the database");
                }

                var album = release.Album.Value;

                if (album.Artist?.Value == null)
                {
                    throw new InvalidOperationException("Unable to write tags: Artist information is missing from the database");
                }

                var albumartist = album.Artist.Value;

                if (track.ArtistMetadata?.Value == null)
                {
                    throw new InvalidOperationException("Unable to write tags: Artist metadata is missing from the database");
                }

                var artist = track.ArtistMetadata.Value;

                string imageFile = null;
                long imageSize = 0;

                if (_configService.EmbedCoverArt)
                {
                    var cover = album.Images.FirstOrDefault(x => x.CoverType == MediaCoverTypes.Cover);
                    if (cover != null)
                    {
                        imageFile = _mediaCoverService.GetCoverPath(album.Id, MediaCoverEntity.Album, cover.CoverType, cover.Extension, null);
                        _logger.Trace("Embedding: {0}", imageFile);
                        var fileInfo = _diskProvider.GetFileInfo(imageFile);
                        if (fileInfo.Exists)
                        {
                            imageSize = fileInfo.Length;
                        }
                        else
                        {
                            imageFile = null;
                        }
                    }
                }

                return new AudioTag
                {
                    Title = track.Title,
                    Performers = new[] { artist.Name },
                    AlbumArtists = new[] { albumartist.Name },
                    Track = (uint)track.AbsoluteTrackNumber,
                    TrackCount = (uint)release.Tracks.Value.Count(x => x.MediumNumber == track.MediumNumber),
                    Album = album.Title,
                    Disc = (uint)track.MediumNumber,
                    DiscCount = (uint)release.Media.Count,

                    // We may have omitted media so index in the list isn't the same as medium number
                    Media = release.Media.SingleOrDefault(x => x.Number == track.MediumNumber)?.Format,
                    Date = release.ReleaseDate,
                    Year = (uint)(album.ReleaseDate?.Year ?? 0),
                    OriginalReleaseDate = album.ReleaseDate,
                    OriginalYear = (uint)(album.ReleaseDate?.Year ?? 0),
                    Publisher = release.Label.FirstOrDefault(),
                    Genres = album.Genres.Any() ? album.Genres.ToArray() : artist.Genres.ToArray(),
                    ImageFile = imageFile,
                    ImageSize = imageSize,
                    MusicBrainzReleaseCountry = IsoCountries.Find(release.Country.FirstOrDefault())?.TwoLetterCode,
                    MusicBrainzReleaseStatus = release.Status.ToLowerInvariant(),
                    MusicBrainzReleaseType = GetReleaseType(album),
                    MusicBrainzReleaseId = release.ForeignReleaseId,
                    MusicBrainzArtistId = artist.ForeignArtistId,
                    MusicBrainzReleaseArtistId = albumartist.ForeignArtistId,
                    MusicBrainzReleaseGroupId = album.ForeignAlbumId,
                    MusicBrainzTrackId = track.ForeignTrackId,
                    MusicBrainzRecordingId = track.ForeignRecordingId,
                    MusicBrainzAlbumComment = album.Disambiguation,
                };
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to get track metadata for {0}", trackfile.Path);
                throw;
            }
        }

        // Primary type first, then any secondary types, separated by ";" (e.g. "album;live"), which Plex reads to group albums by type
        private static string GetReleaseType(Album album)
        {
            var types = new List<string> { album.AlbumType.ToLowerInvariant() };

            if (album.SecondaryTypes != null)
            {
                types.AddRange(album.SecondaryTypes
                    .Where(t => t != SecondaryAlbumType.Studio)
                    .OrderBy(t => t.Id)
                    .Select(t => t.Name.ToLowerInvariant()));
            }

            return string.Join(";", types);
        }

        private void UpdateTrackfileSizeAndModified(TrackFile trackfile, string path)
        {
            // update the saved file size so that the importer doesn't get confused on the next scan
            var fileInfo = _diskProvider.GetFileInfo(path);
            trackfile.Size = fileInfo.Length;
            trackfile.Modified = fileInfo.LastWriteTimeUtc;

            if (trackfile.Id > 0)
            {
                _mediaFileService.Update(trackfile);
            }
        }

        public void RemoveAllTags(string path)
        {
            TagLib.File file = null;
            try
            {
                file = TagLib.File.Create(path);
                file.RemoveTags(TagLib.TagTypes.AllTags);
                file.Save();
            }
            catch (CorruptFileException ex)
            {
                _logger.Warn(ex, $"Tag removal failed for {path}.  File is corrupt");
            }
            catch (Exception ex)
            {
                _logger.ForWarnEvent()
                       .Exception(ex)
                       .Message($"Tag removal failed for {path}")
                       .WriteSentryWarn("Tag removal failed")
                       .Log();
            }
            finally
            {
                file?.Dispose();
            }
        }

        public void RemoveMusicBrainzTags(string path)
        {
            var tags = new AudioTag(path);
            tags.MusicBrainzReleaseCountry = null;
            tags.MusicBrainzReleaseStatus = null;
            tags.MusicBrainzReleaseType = null;
            tags.MusicBrainzReleaseId = null;
            tags.MusicBrainzArtistId = null;
            tags.MusicBrainzReleaseArtistId = null;
            tags.MusicBrainzReleaseGroupId = null;
            tags.MusicBrainzTrackId = null;
            tags.MusicBrainzRecordingId = null;
            tags.MusicBrainzAlbumComment = null;

            _rootFolderWatchingService.ReportFileSystemChangeBeginning(path);
            tags.Write(path);
        }

        private static string Coalesce(string oldValue, string newValue)
        {
            return string.IsNullOrWhiteSpace(newValue) ? oldValue : newValue;
        }

        private static string[] Coalesce(string[] oldValue, string[] newValue)
        {
            return newValue == null || newValue.Length == 0 ? oldValue : newValue;
        }

        private static uint Coalesce(uint oldValue, uint newValue)
        {
            return newValue == 0 ? oldValue : newValue;
        }

        private static DateTime? Coalesce(DateTime? oldValue, DateTime? newValue)
        {
            return newValue == null || newValue == DateTime.MinValue ? oldValue : newValue;
        }

        private void CoalesceMissingTags(AudioTag oldTags, AudioTag newTags)
        {
            newTags.Title = Coalesce(oldTags.Title, newTags.Title);
            newTags.Performers = Coalesce(oldTags.Performers, newTags.Performers);
            newTags.AlbumArtists = Coalesce(oldTags.AlbumArtists, newTags.AlbumArtists);
            newTags.Track =  Coalesce(oldTags.Track, newTags.Track);
            newTags.TrackCount = Coalesce(oldTags.TrackCount, newTags.TrackCount);
            newTags.Album = Coalesce(oldTags.Album, newTags.Album);

            newTags.Disc = Coalesce(oldTags.Disc, newTags.Disc);
            newTags.DiscCount = Coalesce(oldTags.DiscCount, newTags.DiscCount);
            newTags.Media = Coalesce(oldTags.Media, newTags.Media);

            newTags.Date = Coalesce(oldTags.Date, newTags.Date);
            newTags.OriginalReleaseDate = Coalesce(oldTags.OriginalReleaseDate, newTags.OriginalReleaseDate);
            newTags.Year = Coalesce(oldTags.Year, newTags.Year);
            newTags.OriginalYear = Coalesce(oldTags.OriginalYear, newTags.OriginalYear);

            newTags.Publisher = Coalesce(oldTags.Publisher, newTags.Publisher);
            newTags.Genres = Coalesce(oldTags.Genres, newTags.Genres);

            newTags.ImageFile = Coalesce(oldTags.ImageFile, newTags.ImageFile);
            newTags.ImageSize = newTags.ImageFile == null ? oldTags.ImageSize : newTags.ImageSize;

            newTags.MusicBrainzReleaseCountry = Coalesce(oldTags.MusicBrainzReleaseCountry, newTags.MusicBrainzReleaseCountry);
            newTags.MusicBrainzReleaseStatus = Coalesce(oldTags.MusicBrainzReleaseStatus, newTags.MusicBrainzReleaseStatus);
            newTags.MusicBrainzReleaseType = Coalesce(oldTags.MusicBrainzReleaseType, newTags.MusicBrainzReleaseType);
            newTags.MusicBrainzReleaseId = Coalesce(oldTags.MusicBrainzReleaseId, newTags.MusicBrainzReleaseId);
            newTags.MusicBrainzArtistId = Coalesce(oldTags.MusicBrainzArtistId, newTags.MusicBrainzArtistId);
            newTags.MusicBrainzReleaseArtistId = Coalesce(oldTags.MusicBrainzReleaseArtistId, newTags.MusicBrainzReleaseArtistId);
            newTags.MusicBrainzReleaseGroupId = Coalesce(oldTags.MusicBrainzReleaseGroupId, newTags.MusicBrainzReleaseGroupId);
            newTags.MusicBrainzTrackId = Coalesce(oldTags.MusicBrainzTrackId, newTags.MusicBrainzTrackId);
            newTags.MusicBrainzRecordingId = Coalesce(oldTags.MusicBrainzRecordingId, newTags.MusicBrainzRecordingId);
            newTags.MusicBrainzAlbumComment = Coalesce(oldTags.MusicBrainzAlbumComment, newTags.MusicBrainzAlbumComment);
        }

        public void WriteTags(TrackFile trackfile, bool newDownload, bool force = false)
        {
            if (!force)
            {
                if (_configService.WriteAudioTags == WriteAudioTagsType.No ||
                    (_configService.WriteAudioTags == WriteAudioTagsType.NewFiles && !newDownload))
                {
                    return;
                }
            }

            if (trackfile.Tracks.Value.Count > 1)
            {
                _logger.Debug($"File {trackfile} is linked to multiple tracks. Not writing tags.");
                return;
            }

            var path = trackfile.Path;
            var oldTags = ReadAudioTag(path);
            var newTags = GetTrackMetadata(trackfile);

            // We don't overwrite tag when new tag is null or empty
            if (!_configService.ScrubAudioTags)
            {
                CoalesceMissingTags(oldTags, newTags);
            }

            var diff = oldTags.Diff(newTags);

            if (!diff.Any())
            {
                _logger.Debug("No tags update for {0} due to no difference", trackfile);
                return;
            }

            _rootFolderWatchingService.ReportFileSystemChangeBeginning(path);

            if (_configService.ScrubAudioTags)
            {
                _logger.Debug($"Scrubbing tags for {trackfile}");
                RemoveAllTags(path);
            }

            _logger.Debug($"Writing tags for {trackfile}");

            newTags.Write(path);

            UpdateTrackfileSizeAndModified(trackfile, path);

            _eventAggregator.PublishEvent(new TrackFileRetaggedEvent(trackfile.Artist.Value, trackfile, diff, _configService.ScrubAudioTags));
        }

        public void SyncTags(List<Track> tracks)
        {
            if (_configService.WriteAudioTags != WriteAudioTagsType.Sync)
            {
                return;
            }

            // get the tracks to update
            var trackFiles = _mediaFileService.Get(tracks.Where(x => x.TrackFileId > 0).Select(x => x.TrackFileId));

            _logger.Debug($"Syncing audio tags for {trackFiles.Count} files");

            foreach (var file in trackFiles)
            {
                // populate tracks (which should also have release/album/artist set) because
                // not all of the updates will have been committed to the database yet
                file.Tracks = tracks.Where(x => x.TrackFileId == file.Id).ToList();
                WriteTags(file, false);
            }
        }

        public void RemoveMusicBrainzTags(IEnumerable<Album> albums)
        {
            if (_configService.WriteAudioTags < WriteAudioTagsType.AllFiles)
            {
                return;
            }

            foreach (var album in albums)
            {
                var files = _mediaFileService.GetFilesByAlbum(album.Id);
                foreach (var file in files)
                {
                    RemoveMusicBrainzTags(file);
                }
            }
        }

        public void RemoveMusicBrainzTags(IEnumerable<AlbumRelease> releases)
        {
            if (_configService.WriteAudioTags < WriteAudioTagsType.AllFiles)
            {
                return;
            }

            foreach (var release in releases)
            {
                var files = _mediaFileService.GetFilesByRelease(release.Id);
                foreach (var file in files)
                {
                    RemoveMusicBrainzTags(file);
                }
            }
        }

        public void RemoveMusicBrainzTags(IEnumerable<Track> tracks)
        {
            if (_configService.WriteAudioTags < WriteAudioTagsType.AllFiles)
            {
                return;
            }

            var files = _mediaFileService.Get(tracks.Where(x => x.TrackFileId > 0).Select(x => x.TrackFileId));
            foreach (var file in files)
            {
                RemoveMusicBrainzTags(file);
            }
        }

        public void RemoveMusicBrainzTags(TrackFile trackfile)
        {
            if (_configService.WriteAudioTags < WriteAudioTagsType.AllFiles)
            {
                return;
            }

            var path = trackfile.Path;
            _logger.Debug($"Removing MusicBrainz tags for {path}");

            RemoveMusicBrainzTags(path);

            UpdateTrackfileSizeAndModified(trackfile, path);
        }

        public List<RetagTrackFilePreview> GetRetagPreviewsByArtist(int artistId)
        {
            var files = _mediaFileService.GetFilesByArtist(artistId);

            return GetPreviews(files).ToList();
        }

        public List<RetagTrackFilePreview> GetRetagPreviewsByAlbum(int albumId)
        {
            var files = _mediaFileService.GetFilesByAlbum(albumId);

            return GetPreviews(files).ToList();
        }

        private IEnumerable<RetagTrackFilePreview> GetPreviews(List<TrackFile> files)
        {
            foreach (var f in files.OrderBy(x => x.Album.Value.Title)
                     .ThenBy(x => x.Tracks.Value.First().MediumNumber)
                     .ThenBy(x => x.Tracks.Value.First().AbsoluteTrackNumber))
            {
                var file = f;

                if (!f.Tracks.Value.Any())
                {
                    _logger.Warn($"File {f} is not linked to any tracks");
                    continue;
                }

                if (f.Tracks.Value.Count > 1)
                {
                    _logger.Debug($"File {f} is linked to multiple tracks. Not writing tags.");
                    continue;
                }

                var oldTags = ReadAudioTag(f.Path);
                var newTags = GetTrackMetadata(f);

                // We don't overwrite tag when new tag is null or empty
                if (!_configService.ScrubAudioTags)
                {
                    CoalesceMissingTags(oldTags, newTags);
                }

                var diff = oldTags.Diff(newTags);

                if (diff.Any())
                {
                    yield return new RetagTrackFilePreview
                    {
                        ArtistId = file.Artist.Value.Id,
                        AlbumId = file.Album.Value.Id,
                        TrackNumbers = file.Tracks.Value.Select(e => e.AbsoluteTrackNumber).ToList(),
                        TrackFileId = file.Id,
                        Path = file.Path,
                        Changes = diff
                    };
                }
            }
        }

        public void Execute(RetagFilesCommand message)
        {
            var artist = _artistService.GetArtist(message.ArtistId);
            var trackFiles = _mediaFileService.Get(message.Files);

            _logger.ProgressInfo("Re-tagging {0} files for {1}", trackFiles.Count, artist.Name);
            foreach (var file in trackFiles)
            {
                WriteTags(file, false, force: true);
            }

            _logger.ProgressInfo("Selected track files re-tagged for {0}", artist.Name);
        }

        public void Execute(RetagArtistCommand message)
        {
            _logger.Debug("Re-tagging all files for selected artists");
            var artistToRename = _artistService.GetArtists(message.ArtistIds);

            foreach (var artist in artistToRename)
            {
                var trackFiles = _mediaFileService.GetFilesByArtist(artist.Id);
                _logger.ProgressInfo("Re-tagging all files in artist: {0}", artist.Name);
                foreach (var file in trackFiles)
                {
                    WriteTags(file, false, force: true);
                }

                _logger.ProgressInfo("All track files re-tagged for {0}", artist.Name);
            }
        }
    }
}
