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

            var subFolders = new Dictionary<string, string[]>();

            // get files in database that are missing on disk and remove from database
            var missingFiles = dbFiles.ExceptBy(x => x.Path, filesOnDisk, x => x, PathEqualityComparer.Instance)
                                      .Where(x => !ExistsInSimilarFolder(folder, x.Path, subFolders))
                                      .ToList();

            _logger.Debug("The following files no longer exist on disk, removing from db:\n{0}",
                          string.Join("\n", missingFiles.Select(x => x.Path)));

            _mediaFileService.DeleteMany(missingFiles, DeleteMediaFileReason.MissingFromDisk);

            // get any tracks matched to these trackfiles and unlink them
            var orphanedTracks = _trackService.GetTracksByFileId(missingFiles.Select(x => x.Id));
            orphanedTracks.ForEach(x => x.TrackFileId = 0);
            _trackService.SetFileIds(orphanedTracks);
        }

        private bool ExistsInSimilarFolder(string folder, string path, Dictionary<string, string[]> subFolders)
        {
            // The database ignores case when it looks for files in a folder. Where file systems are case sensitive
            // that also returns the files of another folder, for example those of SCANDAL for Scandal
            var scannedFolder = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (!OsInfo.IsLinux ||
                path.StartsWith(scannedFolder, StringComparison.Ordinal) ||
                !_diskProvider.FileExists(path))
            {
                return false;
            }

            // Some mounts ignore case (SMB shares for example), so the file can be found by the old name of a
            // renamed folder. Only keep it if each of its folders is listed with exactly this name
            var directory = Path.GetDirectoryName(path);

            while (directory != null && !scannedFolder.StartsWith(directory, StringComparison.Ordinal))
            {
                var parent = Path.GetDirectoryName(directory);

                if (!subFolders.TryGetValue(parent, out var names))
                {
                    names = _diskProvider.GetDirectories(parent).ToArray();
                    subFolders.Add(parent, names);
                }

                if (!names.Contains(directory, StringComparer.Ordinal))
                {
                    return false;
                }

                directory = parent;
            }

            return true;
        }
    }
}
