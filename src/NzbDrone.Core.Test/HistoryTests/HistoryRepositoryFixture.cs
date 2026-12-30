using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.History;
using NzbDrone.Core.Music;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.HistoryTests
{
    [TestFixture]
    public class HistoryRepositoryFixture : DbTest<EntityHistoryRepository, EntityHistory>
    {
        [Test]
        public void should_read_write_dictionary()
        {
            var history = Builder<EntityHistory>.CreateNew()
                .With(c => c.Quality = new QualityModel())
                .BuildNew();

            history.Data.Add("key1", "value1");
            history.Data.Add("key2", "value2");

            Subject.Insert(history);

            StoredModel.Data.Should().HaveCount(2);
        }

        [Test]
        public void should_get_download_history()
        {
            var historyBluray = Builder<EntityHistory>.CreateNew()
                .With(c => c.Quality = new QualityModel(Quality.MP3_320))
                .With(c => c.ArtistId = 12)
                .With(c => c.EventType = EntityHistoryEventType.Grabbed)
                .BuildNew();

            var historyDvd = Builder<EntityHistory>.CreateNew()
                .With(c => c.Quality = new QualityModel(Quality.MP3_192))
                .With(c => c.ArtistId = 12)
                .With(c => c.EventType = EntityHistoryEventType.Grabbed)
             .BuildNew();

            Subject.Insert(historyBluray);
            Subject.Insert(historyDvd);

            var downloadHistory = Subject.FindDownloadHistory(12, new QualityModel(Quality.MP3_320));

            downloadHistory.Should().HaveCount(1);
        }

        private EntityHistory GivenHistory(int artistId, int albumId, int trackId)
        {
            var history = Builder<EntityHistory>.CreateNew()
                .With(h => h.Id = 0)
                .With(h => h.Quality = new QualityModel(Quality.FLAC))
                .With(h => h.ArtistId = artistId)
                .With(h => h.AlbumId = albumId)
                .With(h => h.TrackId = trackId)
                .With(h => h.EventType = EntityHistoryEventType.TrackFileImported)
                .BuildNew();

            return Subject.Insert(history);
        }

        private Album GivenAlbum()
        {
            return Db.Insert(Builder<Album>.CreateNew()
                .With(a => a.Id = 0)
                .BuildNew());
        }

        private Track GivenTrack()
        {
            return Db.Insert(Builder<Track>.CreateNew()
                .With(t => t.Id = 0)
                .BuildNew());
        }

        [Test]
        public void get_by_artist_should_include_album_and_track()
        {
            var album = GivenAlbum();
            var track = GivenTrack();
            GivenHistory(12, album.Id, track.Id);

            var history = Subject.GetByArtist(12, null);

            history.Should().HaveCount(1);
            history.First().Album.Should().NotBeNull();
            history.First().Album.Id.Should().Be(album.Id);
            history.First().Track.Should().NotBeNull();
            history.First().Track.Id.Should().Be(track.Id);
        }

        [Test]
        public void get_by_artist_should_return_history_without_album_or_track()
        {
            GivenHistory(12, 0, 0);

            var history = Subject.GetByArtist(12, null);

            history.Should().HaveCount(1);
            history.First().Album.Should().BeNull();
            history.First().Track.Should().BeNull();
        }

        [Test]
        public void get_by_album_should_include_track()
        {
            var album = GivenAlbum();
            var track = GivenTrack();
            GivenHistory(12, album.Id, track.Id);

            var history = Subject.GetByAlbum(album.Id, null);

            history.Should().HaveCount(1);
            history.First().Album.Id.Should().Be(album.Id);
            history.First().Track.Should().NotBeNull();
            history.First().Track.Id.Should().Be(track.Id);
        }
    }
}
