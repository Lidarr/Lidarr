using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.TrackImport.Aggregation;
using NzbDrone.Core.MediaFiles.TrackImport.Aggregation.Aggregators;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.TrackImport.Aggregation
{
    [TestFixture]
    public class AugmentingServiceFixture : CoreTest<AugmentingService>
    {
        private const string SceneName = "artist.title-album.title.FLAC-ingot";

        private LocalTrack _localTrack;

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IEnumerable<IAggregate<LocalTrack>>>(new List<IAggregate<LocalTrack>>());
            Mocker.SetConstant<IEnumerable<IAggregate<LocalAlbumRelease>>>(new List<IAggregate<LocalAlbumRelease>>());

            _localTrack = new LocalTrack
            {
                Path = Path.Combine(@"C:\Test\Unsorted".AsOsAgnostic(), "01 - Track Title.flac"),
                FileTrackInfo = new ParsedTrackInfo(),
                DownloadClientAlbumInfo = new ParsedAlbumInfo { ReleaseTitle = SceneName }
            };
        }

        [Test]
        public void should_set_scene_name_when_scene_source()
        {
            _localTrack.SceneSource = true;

            Subject.Augment(_localTrack, false).SceneName.Should().Be(SceneName);
        }

        [Test]
        public void should_not_set_scene_name_when_not_scene_source()
        {
            _localTrack.SceneSource = false;

            Subject.Augment(_localTrack, false).SceneName.Should().BeNull();
        }
    }
}
