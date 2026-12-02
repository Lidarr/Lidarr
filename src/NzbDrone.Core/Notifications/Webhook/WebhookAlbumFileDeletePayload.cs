using System.Collections.Generic;
using NzbDrone.Core.MediaFiles;

namespace NzbDrone.Core.Notifications.Webhook
{
    public class WebhookAlbumFileDeletePayload : WebhookPayload
    {
        public WebhookArtist Artist { get; set; }
        public WebhookAlbum Album { get; set; }
        public List<WebhookTrackFile> TrackFiles { get; set; }
        public DeleteMediaFileReason DeleteReason { get; set; }
    }
}
