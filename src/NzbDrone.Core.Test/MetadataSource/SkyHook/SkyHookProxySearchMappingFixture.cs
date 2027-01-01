using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cloud;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.SkyHook
{
    [TestFixture]
    public class SkyHookProxySearchMappingFixture : CoreTest<SkyHookProxy>
    {
        private const string AbbaId = "d87e52c5-bb8d-4da8-b941-9f4928627dc8";
        private const string UnknownArtistId = "125ec42a-7229-4250-afc5-e057484327fe";

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<ILidarrCloudRequestBuilder>(new LidarrCloudRequestBuilder());
            Mocker.SetConstant<IMetadataRequestBuilder>(Mocker.Resolve<MetadataRequestBuilder>());
        }

        private static AlbumResource GivenAlbum(string id, string title, string trackArtistId)
        {
            return new AlbumResource
            {
                Id = id,
                Title = title,
                Type = "Album",
                ArtistId = AbbaId,
                Artists = new List<ArtistResource> { new ArtistResource { Id = AbbaId, ArtistName = "ABBA" } },
                SecondaryTypes = new List<string>(),
                Releases = new List<ReleaseResource>
                {
                    new ReleaseResource
                    {
                        Id = id + "-release",
                        Title = title,
                        Status = "Official",
                        Media = new List<MediumResource> { new MediumResource { Name = "", Format = "CD", Position = 1 } },
                        Tracks = new List<TrackResource>
                        {
                            new TrackResource { Id = id + "-track", RecordingId = id + "-recording", ArtistId = trackArtistId, TrackName = "Dancing Queen", TrackNumber = "1", TrackPosition = 1, MediumNumber = 1 }
                        }
                    }
                }
            };
        }

        private void GivenSearchResults(params AlbumResource[] albums)
        {
            var json = albums.ToList().ToJson();

            Mocker.GetMock<IHttpClient>()
                .Setup(s => s.Get<List<AlbumResource>>(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) => new HttpResponse<List<AlbumResource>>(new HttpResponse(r, new HttpHeader(), json)));
        }

        [Test]
        public void should_map_album_search_results_when_a_track_artist_is_missing_from_the_album_artists()
        {
            GivenSearchResults(
                GivenAlbum("fb63db44-146f-41c5-b0af-755454f3a7f3", "ABBA Gold", AbbaId),
                GivenAlbum("ada027ab-a93a-4bb1-baad-9cdaaf99bb1c", "The Golden Music of ABBA", UnknownArtistId));

            var result = Subject.SearchForNewAlbum("abba gold", null);

            result.Should().HaveCount(2);

            var track = result.Single(x => x.Title == "The Golden Music of ABBA").AlbumReleases.Value.Single().Tracks.Value.Single();
            track.ArtistMetadata.Value.ForeignArtistId.Should().Be(AbbaId);
        }
    }
}
