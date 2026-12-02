using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Music;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.NotificationTests
{
    public class NotificationServiceFixture : CoreTest<NotificationService>
    {
        private Mock<INotification> _notification;
        private NotificationDefinition _definition;
        private List<AlbumFileDeleteMessage> _messages;

        [SetUp]
        public void SetUp()
        {
            _messages = new List<AlbumFileDeleteMessage>();
            _notification = new Mock<INotification>();
            var settings = new Mock<IProviderConfig>();
            settings.Setup(s => s.Validate()).Returns(new NzbDroneValidationResult());

            var implementation = _notification.Object.GetType();
            _definition = new NotificationDefinition
            {
                Id = 1,
                Implementation = implementation.Name,
                OnAlbumFileDelete = true,
                Settings = settings.Object
            };

            _notification.SetupProperty(n => n.Definition);
            _notification.SetupGet(n => n.SupportsOnAlbumDelete).Returns(true);
            _notification.SetupGet(n => n.SupportsOnAlbumFileDelete).Returns(true);
            _notification.Setup(n => n.OnAlbumFileDelete(It.IsAny<AlbumFileDeleteMessage>()))
                .Callback<AlbumFileDeleteMessage>(_messages.Add);

            Mocker.GetMock<INotificationRepository>().Setup(r => r.All()).Returns(new[] { _definition });
            Mocker.GetMock<INotificationStatusService>().Setup(s => s.GetBlockedProviders()).Returns(new List<NotificationStatus>());
            Mocker.GetMock<IServiceProvider>().Setup(s => s.GetService(implementation)).Returns(_notification.Object);
            Mocker.SetConstant<IEnumerable<INotification>>(new[] { _notification.Object });
            Mocker.SetConstant<INotificationFactory>(Mocker.Resolve<NotificationFactory>());
        }

        private Album WithAlbum(int id)
        {
            var album = new Album { Id = id, Title = "Album " + id, Artist = new Artist { Id = 1 } };
            Mocker.GetMock<IAlbumService>().Setup(s => s.GetAlbum(id)).Returns(album);
            return album;
        }

        [Test]
        public void should_group_deleted_files_for_the_same_album_and_reason()
        {
            var album = WithAlbum(1);
            var firstFile = new TrackFile { Id = 1, AlbumId = album.Id };
            var secondFile = new TrackFile { Id = 2, AlbumId = album.Id };

            Subject.Handle(new TrackFileDeletedEvent(firstFile, DeleteMediaFileReason.Manual));
            Subject.Handle(new TrackFileDeletedEvent(secondFile, DeleteMediaFileReason.Manual));
            _messages.Should().BeEmpty();

            Subject.FlushAlbumFileDeletes();
            Subject.FlushAlbumFileDeletes();

            var message = _messages.Should().ContainSingle().Which;
            message.Album.Should().BeSameAs(album);
            message.Artist.Should().BeSameAs(album.Artist.Value);
            message.TrackFiles.Should().Equal(firstFile, secondFile);
            message.Reason.Should().Be(DeleteMediaFileReason.Manual);
            message.Message.Should().Be("Album 1 - 2 track files deleted");
        }

        [Test]
        public void should_skip_notifications_whose_tags_do_not_match_the_artist()
        {
            var album = WithAlbum(1);
            var trackFile = new TrackFile { Id = 1, AlbumId = album.Id };
            _definition.Tags = new HashSet<int> { 5 };

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.Manual));

            Subject.FlushAlbumFileDeletes();

            _notification.Verify(n => n.OnAlbumFileDelete(It.IsAny<AlbumFileDeleteMessage>()), Times.Never());
            ExceptionVerification.AssertNoUnexpectedLogs();
        }

        [Test]
        public void should_send_separate_notifications_for_different_albums()
        {
            var firstAlbum = WithAlbum(1);
            var secondAlbum = WithAlbum(2);
            var firstFile = new TrackFile { Id = 1, AlbumId = firstAlbum.Id };
            var secondFile = new TrackFile { Id = 2, AlbumId = secondAlbum.Id };

            Subject.Handle(new TrackFileDeletedEvent(firstFile, DeleteMediaFileReason.Manual));
            Subject.Handle(new TrackFileDeletedEvent(secondFile, DeleteMediaFileReason.Manual));

            Subject.FlushAlbumFileDeletes();

            _messages.Should().HaveCount(2);
            _messages.Should().ContainSingle(m => m.Album == firstAlbum).Which.TrackFiles.Should().Equal(firstFile);
            _messages.Should().ContainSingle(m => m.Album == secondAlbum).Which.TrackFiles.Should().Equal(secondFile);
        }

        [Test]
        public void should_send_separate_notifications_for_different_reasons_for_the_same_album()
        {
            var album = WithAlbum(1);
            var firstFile = new TrackFile { Id = 1, AlbumId = album.Id };
            var secondFile = new TrackFile { Id = 2, AlbumId = album.Id };

            Subject.Handle(new TrackFileDeletedEvent(firstFile, DeleteMediaFileReason.Manual));
            Subject.Handle(new TrackFileDeletedEvent(secondFile, DeleteMediaFileReason.MissingFromDisk));

            Subject.FlushAlbumFileDeletes();

            _messages.Should().HaveCount(2);
            _messages.Should().ContainSingle(m => m.Reason == DeleteMediaFileReason.Manual).Which.TrackFiles.Should().Equal(firstFile);
            _messages.Should().ContainSingle(m => m.Reason == DeleteMediaFileReason.MissingFromDisk).Which.TrackFiles.Should().Equal(secondFile);
        }

        [Test]
        public void should_skip_files_deleted_during_an_upgrade_if_for_upgrade_is_disabled()
        {
            var album = WithAlbum(1);
            var trackFile = new TrackFile { Id = 1, AlbumId = album.Id };
            _definition.OnAlbumFileDeleteForUpgrade = false;

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.Upgrade));

            Subject.FlushAlbumFileDeletes();

            _notification.Verify(n => n.OnAlbumFileDelete(It.IsAny<AlbumFileDeleteMessage>()), Times.Never());
        }

        [Test]
        public void should_notify_files_deleted_during_an_upgrade_if_for_upgrade_is_enabled()
        {
            var album = WithAlbum(1);
            var trackFile = new TrackFile { Id = 1, AlbumId = album.Id };
            _definition.OnAlbumFileDeleteForUpgrade = true;

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.Upgrade));

            Subject.FlushAlbumFileDeletes();

            _messages.Should().ContainSingle().Which.Reason.Should().Be(DeleteMediaFileReason.Upgrade);
        }

        [Test]
        public void should_notify_non_upgrade_deletes_if_for_upgrade_is_disabled()
        {
            var album = WithAlbum(1);
            var trackFile = new TrackFile { Id = 1, AlbumId = album.Id };
            _definition.OnAlbumFileDeleteForUpgrade = false;

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.Manual));

            Subject.FlushAlbumFileDeletes();

            _messages.Should().ContainSingle();
        }

        [Test]
        public void should_skip_notifications_disabled_for_album_file_deletes()
        {
            var album = WithAlbum(1);
            var trackFile = new TrackFile { Id = 1, AlbumId = album.Id };
            _definition.OnAlbumDelete = true;
            _definition.OnAlbumFileDelete = false;

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.Manual));

            Subject.FlushAlbumFileDeletes();

            _notification.Verify(n => n.OnAlbumFileDelete(It.IsAny<AlbumFileDeleteMessage>()), Times.Never());
        }

        [Test]
        public void should_not_be_enabled_by_for_upgrade_alone()
        {
            var definition = new NotificationDefinition { OnAlbumFileDeleteForUpgrade = true };

            definition.Enable.Should().BeFalse();
        }

        [Test]
        public void should_skip_without_error_if_album_no_longer_exists()
        {
            var trackFile = new TrackFile { Id = 1, AlbumId = 5 };

            Mocker.GetMock<IAlbumService>()
                  .Setup(s => s.GetAlbum(5))
                  .Throws(new ModelNotFoundException(typeof(Album), 5));

            Subject.Handle(new TrackFileDeletedEvent(trackFile, DeleteMediaFileReason.MissingFromDisk));

            Subject.FlushAlbumFileDeletes();

            _notification.Verify(n => n.OnAlbumFileDelete(It.IsAny<AlbumFileDeleteMessage>()), Times.Never());
            ExceptionVerification.AssertNoUnexpectedLogs();
        }
    }
}
