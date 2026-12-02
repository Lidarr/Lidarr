using System.Collections.Generic;
using FizzWare.NBuilder;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Music;
using NzbDrone.Core.Music.Events;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.AlbumServiceTests
{
    [TestFixture]
    public class HandleTrackFileDeletedFixture : CoreTest<AlbumService>
    {
        private Album _album;
        private TrackFile _trackFile;

        [SetUp]
        public void Setup()
        {
            _album = Builder<Album>.CreateNew()
                                   .With(a => a.Id = 1)
                                   .With(a => a.Monitored = true)
                                   .Build();

            _trackFile = Builder<TrackFile>.CreateNew()
                                           .With(f => f.AlbumId = _album.Id)
                                           .With(f => f.Tracks = new List<Track> { new Track { Id = 1 } })
                                           .Build();

            Mocker.GetMock<IAlbumRepository>()
                  .Setup(s => s.Find(_album.Id))
                  .Returns(_album);

            Mocker.GetMock<IAlbumRepository>()
                  .Setup(s => s.Get(_album.Id))
                  .Returns(_album);
        }

        private void GivenAutoUnmonitor(bool enabled)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AutoUnmonitorPreviouslyDownloadedTracks)
                  .Returns(enabled);
        }

        private void VerifyUnmonitored(Times times)
        {
            Mocker.GetMock<IAlbumRepository>()
                  .Verify(v => v.SetMonitoredFlat(_album, false), times);
        }

        [TestCase(DeleteMediaFileReason.MissingFromDisk)]
        [TestCase(DeleteMediaFileReason.Manual)]
        public void should_unmonitor_album_if_autoUnmonitor_is_true(DeleteMediaFileReason reason)
        {
            GivenAutoUnmonitor(true);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, reason));

            VerifyUnmonitored(Times.Once());
        }

        [Test]
        public void should_leave_album_monitored_if_autoUnmonitor_is_false()
        {
            GivenAutoUnmonitor(false);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.MissingFromDisk));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_leave_album_monitored_if_autoUnmonitor_is_true_and_is_for_an_upgrade()
        {
            GivenAutoUnmonitor(true);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.Upgrade));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_leave_album_monitored_if_autoUnmonitor_is_true_and_is_for_manual_override()
        {
            GivenAutoUnmonitor(true);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.ManualOverride));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_leave_album_monitored_if_file_is_still_on_disk()
        {
            GivenAutoUnmonitor(true);

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(_trackFile.Path))
                  .Returns(true);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.Manual));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_leave_album_monitored_if_file_was_not_linked_to_tracks()
        {
            GivenAutoUnmonitor(true);
            _trackFile.Tracks = new List<Track>();

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.Manual));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_not_publish_album_edited_event_when_unmonitoring()
        {
            GivenAutoUnmonitor(true);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.Manual));

            VerifyUnmonitored(Times.Once());
            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<AlbumEditedEvent>()), Times.Never());
        }

        [Test]
        public void should_not_change_album_that_is_already_unmonitored()
        {
            GivenAutoUnmonitor(true);
            _album.Monitored = false;

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.MissingFromDisk));

            VerifyUnmonitored(Times.Never());
        }

        [Test]
        public void should_not_fail_if_album_no_longer_exists()
        {
            GivenAutoUnmonitor(true);

            Mocker.GetMock<IAlbumRepository>()
                  .Setup(s => s.Find(_album.Id))
                  .Returns((Album)null);

            Subject.Handle(new TrackFileDeletedEvent(_trackFile, DeleteMediaFileReason.MissingFromDisk));

            VerifyUnmonitored(Times.Never());
        }
    }
}
