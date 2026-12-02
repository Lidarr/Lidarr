using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Music;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tags;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.NotificationTests.Webhook
{
    [TestFixture]
    public class WebhookAlbumFileDeleteFixture : CoreTest<NzbDrone.Core.Notifications.Webhook.Webhook>
    {
        [Test]
        public void should_include_deleted_track_files_in_payload()
        {
            Mocker.GetMock<ITagRepository>()
                  .Setup(s => s.GetTags(It.IsAny<HashSet<int>>()))
                  .Returns(new List<Tag>());

            var message = new AlbumFileDeleteMessage
            {
                Artist = new Artist(),
                Album = new Album { Id = 1, Title = "Album Title" },
                Reason = DeleteMediaFileReason.Manual,
                TrackFiles = new List<TrackFile>
                {
                    new TrackFile { Id = 1, Path = "/music/Artist/Album/01.flac", Quality = new QualityModel(Quality.FLAC) },
                    new TrackFile { Id = 2, Path = "/music/Artist/Album/02.flac", Quality = new QualityModel(Quality.FLAC) }
                }
            };

            var payload = Subject.BuildOnAlbumFileDelete(message);

            payload.TrackFiles.Should().HaveCount(2);
            payload.TrackFiles[0].Path.Should().Be("/music/Artist/Album/01.flac");
            payload.TrackFiles[1].Id.Should().Be(2);
            payload.DeleteReason.Should().Be(DeleteMediaFileReason.Manual);
        }
    }
}
