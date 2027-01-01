using System.Linq;
using Dapper;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Music;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.ArtistServiceTests
{
    [TestFixture]
    public class GetAllArtistsFixture : DbTest
    {
        private ArtistService _subject;
        private ArtistRepository _artistRepo;
        private ArtistMetadataRepository _artistMetadataRepo;

        [SetUp]
        public void Setup()
        {
            _artistRepo = Mocker.Resolve<ArtistRepository>();
            _artistMetadataRepo = Mocker.Resolve<ArtistMetadataRepository>();
            Mocker.SetConstant<IArtistRepository>(_artistRepo);
            _subject = Mocker.Resolve<ArtistService>();
        }

        private Artist AddArtist(string name, string foreignId)
        {
            var metadata = Builder<ArtistMetadata>.CreateNew()
                .With(a => a.Id = 0)
                .With(a => a.Name = name)
                .BuildNew();

            var artist = Builder<Artist>.CreateNew()
                .With(a => a.Id = 0)
                .With(a => a.Metadata = metadata)
                .With(a => a.CleanName = Parser.Parser.CleanArtistName(name))
                .With(a => a.ForeignArtistId = foreignId)
                .BuildNew();

            _artistMetadataRepo.Insert(metadata);
            artist.ArtistMetadataId = metadata.Id;
            _artistRepo.Insert(artist);

            return artist;
        }

        [Test]
        public void get_all_artists_should_return_artists_when_metadata_links_json_is_corrupt()
        {
            var artist = AddArtist("GAYLE", "a5b97462-9a53-4a90-a9d5-5b4f604db50a");

            using (var connection = Db.OpenConnection())
            {
                connection.Execute("UPDATE \"ArtistMetadata\" SET \"Links\" = @links WHERE \"Id\" = @id", new
                {
                    links = "[{\"url\":\"https://example.com\",\"name\":\"official\"},\"url\":\"https://corrupt.example.com\"]",
                    id = artist.ArtistMetadataId
                });
            }

            var artists = _subject.GetAllArtists();

            artists.Should().ContainSingle();
            artists.Single().Metadata.Value.Links.Should().BeEmpty();
        }
    }
}
