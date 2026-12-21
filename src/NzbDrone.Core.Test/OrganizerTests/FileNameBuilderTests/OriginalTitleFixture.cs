using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Music;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.OrganizerTests.FileNameBuilderTests
{
    [TestFixture]
    public class OriginalTitleFixture : CoreTest<FileNameBuilder>
    {
        private Artist _artist;
        private Album _album;
        private Medium _medium;
        private AlbumRelease _release;
        private Track _track;
        private TrackFile _trackFile;
        private NamingConfig _namingConfig;

        [SetUp]
        public void Setup()
        {
            _artist = Builder<Artist>
                    .CreateNew()
                    .With(s => s.Name = "My Artist")
                    .With(s => s.Metadata = new ArtistMetadata { Name = "My Artist" })
                    .Build();

            _medium = Builder<Medium>
                .CreateNew()
                .With(m => m.Number = 1)
                .Build();

            _release = Builder<AlbumRelease>
                .CreateNew()
                .With(s => s.Media = new List<Medium> { _medium })
                .Build();

            _album = Builder<Album>
                .CreateNew()
                .With(s => s.Title = "My Album")
                .Build();

            _track = Builder<Track>.CreateNew()
                            .With(e => e.Title = "City Sushi")
                            .With(e => e.AbsoluteTrackNumber = 6)
                            .With(e => e.AlbumRelease = _release)
                            .With(e => e.MediumNumber = _medium.Number)
                            .With(e => e.ArtistMetadata = _artist.Metadata)
                            .Build();

            _trackFile = new TrackFile { Id = 5, Quality = new QualityModel(Quality.MP3_256), ReleaseGroup = "LidarrTest" };

            _namingConfig = NamingConfig.Default;
            _namingConfig.RenameTracks = true;

            Mocker.GetMock<INamingConfigService>()
                  .Setup(c => c.GetConfig()).Returns(_namingConfig);

            Mocker.GetMock<IQualityDefinitionService>()
                .Setup(v => v.Get(Moq.It.IsAny<Quality>()))
                .Returns<Quality>(v => Quality.DefaultQualityDefinitions.First(c => c.Quality == v));

            Mocker.GetMock<ICustomFormatService>()
                  .Setup(v => v.All())
                  .Returns(new List<CustomFormat>());
        }

        private string BuildFileName()
        {
            return Subject.BuildTrackFileName(new List<Track> { _track }, _artist, _album, _trackFile);
        }

        [Test]
        public void should_include_original_title_if_not_current_file_name()
        {
            _trackFile.SceneName = "my.artist-my.album-FLAC-GROUP";
            _trackFile.Path = "/music/My Artist/My Album/My Artist - 06 - City Sushi.flac";
            _namingConfig.StandardTrackFormat = "{Artist Name} - {track:00} - {Track Title} {[Original Title]}";

            BuildFileName().Should().Be("My Artist - 06 - City Sushi [my.artist-my.album-FLAC-GROUP]");
        }

        [Test]
        public void should_include_current_filename_if_not_renaming_files()
        {
            _trackFile.SceneName = null;
            _trackFile.Path = "/music/My Artist/My Album/my.artist.06.city.sushi.flac";
            _namingConfig.RenameTracks = false;

            Subject.BuildTrackFileName(new List<Track> { _track }, _artist, _album, _trackFile, ".flac")
                   .Should().Be("my.artist.06.city.sushi.flac");
        }

        [Test]
        public void should_include_current_filename_if_not_including_track_number_token()
        {
            _trackFile.SceneName = null;
            _trackFile.Path = "/music/My Artist/My Album/my.artist.06.city.sushi.flac";
            _namingConfig.StandardTrackFormat = "{Original Title} {Quality Title}";

            BuildFileName().Should().Be("my.artist.06.city.sushi MP3-256");
        }

        [Test]
        public void should_not_include_current_filename_if_including_track_number_token()
        {
            _trackFile.SceneName = null;
            _trackFile.Path = "/music/My Artist/My Album/My Artist - 06 - City Sushi.flac";
            _namingConfig.StandardTrackFormat = "{Artist Name} - {track:00} - {Track Title} {[Original Title]}";

            BuildFileName().Should().Be("My Artist - 06 - City Sushi");
        }

        [Test]
        public void should_include_current_filename_for_new_file_if_including_track_number_token()
        {
            _trackFile.Id = 0;
            _trackFile.SceneName = null;
            _trackFile.Path = "/downloads/my.artist.06.city.sushi.flac";
            _namingConfig.StandardTrackFormat = "{Artist Name} - {track:00} - {Track Title} {[Original Title]}";

            BuildFileName().Should().Be("My Artist - 06 - City Sushi [my.artist.06.city.sushi]");
        }

        [Test]
        public void should_not_include_current_filename_token_for_existing_file_if_including_track_number_token()
        {
            _trackFile.SceneName = "my.artist-my.album-FLAC-GROUP";
            _trackFile.Path = "/music/My Artist/My Album/My Artist - 06 - City Sushi.flac";
            _namingConfig.StandardTrackFormat = "{Artist Name} - {track:00} {[Original Filename]}";

            BuildFileName().Should().Be("My Artist - 06");
        }
    }
}
