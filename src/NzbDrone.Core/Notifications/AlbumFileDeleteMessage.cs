using System.Collections.Generic;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Music;

namespace NzbDrone.Core.Notifications
{
    public class AlbumFileDeleteMessage
    {
        public string Message { get; set; }
        public Artist Artist { get; set; }
        public Album Album { get; set; }
        public List<TrackFile> TrackFiles { get; set; }
        public DeleteMediaFileReason Reason { get; set; }

        public override string ToString()
        {
            return Message;
        }
    }
}
