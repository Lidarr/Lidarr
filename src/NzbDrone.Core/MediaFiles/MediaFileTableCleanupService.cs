using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Music;

namespace NzbDrone.Core.MediaFiles
{
    public interface IMediaFileTableCleanupService
    {
        void Clean(string folder, List<string> filesOnDisk);
    }

    public class MediaFileTableCleanupService : IMediaFileTableCleanupService
    {
        private readonly IMediaFileService _mediaFileService;
        private readonly ITrackService _trackService;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public MediaFileTableCleanupService(IMediaFileService mediaFileService,
                                            ITrackService trackService,
                                            IDiskProvider diskProvider,
                                            Logger logger)
        {
            _mediaFileService = mediaFileService;
            _trackService = trackService;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public void Clean(string folder, List<string> filesOnDisk)
        {
            var dbFiles = _mediaFileService.GetFilesWithBasePath(folder);

            // get files in database that are missing on disk and remove from database
            var missingFiles = dbFiles.ExceptBy(x => x.Path, filesOnDisk, x => x, PathEqualityComparer.Instance)
                                      .Where(x => !ExistsInSimilarFolder(folder, x.Path))
                                      .ToList();

            _logger.Debug("The following files no longer exist on disk, removing from db:\n{0}",
                          string.Join("\n", missingFiles.Select(x => x.Path)));

            _mediaFileService.DeleteMany(missingFiles, DeleteMediaFileReason.MissingFromDisk);

            // get any tracks matched to these trackfiles and unlink them
            var orphanedTracks = _trackService.GetTracksByFileId(missingFiles.Select(x => x.Id));
            orphanedTracks.ForEach(x => x.TrackFileId = 0);
            _trackService.SetFileIds(orphanedTracks);
        }

        private bool ExistsInSimilarFolder(string folder, string path)
        {
            // The database ignores case when it looks for files in a folder. Where file systems are case sensitive
            // that also returns the files of another folder, for example those of SCANDAL for Scandal
            return OsInfo.IsLinux &&
                   !path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                   _diskProvider.FileExists(path);
        }
    }
}
