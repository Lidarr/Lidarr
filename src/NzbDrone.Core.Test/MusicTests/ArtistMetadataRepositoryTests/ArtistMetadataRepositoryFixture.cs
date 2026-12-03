using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Music;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.ArtistRepositoryTests
{
    [TestFixture]

    public class ArtistMetadataRepositoryFixture : DbTest<ArtistMetadataRepository, ArtistMetadata>
    {
        private ArtistMetadataRepository _artistMetadataRepo;
        private List<ArtistMetadata> _metadataList;

        [SetUp]
        public void Setup()
        {
            _artistMetadataRepo = Mocker.Resolve<ArtistMetadataRepository>();
            _metadataList = Builder<ArtistMetadata>.CreateListOfSize(10).All().With(x => x.Id = 0).BuildList();
        }

        [Test]
        public void upsert_many_should_insert_list_of_new()
        {
            var updated = _artistMetadataRepo.UpsertMany(_metadataList);
            AllStoredModels.Should().HaveCount(_metadataList.Count);
            updated.Should().BeTrue();
        }

        [Test]
        public void upsert_many_should_upsert_existing_with_id_0()
        {
            var clone = _metadataList.JsonClone();
            var updated = _artistMetadataRepo.UpsertMany(clone);

            updated.Should().BeTrue();
            AllStoredModels.Should().HaveCount(_metadataList.Count);

            updated = _artistMetadataRepo.UpsertMany(_metadataList);
            updated.Should().BeFalse();
            AllStoredModels.Should().HaveCount(_metadataList.Count);
        }

        [Test]
        public void upsert_many_should_upsert_mixed_list_of_old_and_new()
        {
            var clone = _metadataList.Take(5).ToList().JsonClone();
            var updated = _artistMetadataRepo.UpsertMany(clone);

            updated.Should().BeTrue();
            AllStoredModels.Should().HaveCount(clone.Count);

            updated = _artistMetadataRepo.UpsertMany(_metadataList);
            updated.Should().BeTrue();
            AllStoredModels.Should().HaveCount(_metadataList.Count);
        }

        [Test]
        public void upsert_many_should_not_clobber_metadata_missing_from_album_artists()
        {
            var existingMetadata = _metadataList.First();
            existingMetadata.Overview = "Existing artist overview";
            existingMetadata.Images = new List<MediaCover.MediaCover> { new MediaCover.MediaCover(MediaCoverTypes.Poster, "https://example.com/poster.jpg") };
            existingMetadata.Links = new List<Links> { new Links { Name = "home", Url = "https://example.com" } };
            existingMetadata.Genres = new List<string> { "Rock" };

            var updated = _artistMetadataRepo.UpsertMany(new List<ArtistMetadata> { existingMetadata });
            updated.Should().BeTrue();

            var albumMetadata = existingMetadata.JsonClone();
            albumMetadata.Id = 0;
            albumMetadata.Overview = null;
            albumMetadata.Images = new List<MediaCover.MediaCover>();

            updated = _artistMetadataRepo.UpsertMany(new List<ArtistMetadata> { albumMetadata });

            updated.Should().BeFalse();

            var stored = AllStoredModels.Single(x => x.ForeignArtistId == existingMetadata.ForeignArtistId);
            stored.Overview.Should().Be(existingMetadata.Overview);
            stored.Images.Should().BeEquivalentTo(existingMetadata.Images);
            stored.Links.Should().BeEquivalentTo(existingMetadata.Links);
            stored.Genres.Should().BeEquivalentTo(existingMetadata.Genres);
        }

        [Test]
        public void upsert_many_should_update_non_empty_metadata()
        {
            var existingMetadata = _metadataList.First();
            var updated = _artistMetadataRepo.UpsertMany(new List<ArtistMetadata> { existingMetadata });
            updated.Should().BeTrue();

            var albumMetadata = existingMetadata.JsonClone();
            albumMetadata.Id = 0;
            albumMetadata.Overview = "Updated artist overview";
            albumMetadata.Images = new List<MediaCover.MediaCover> { new MediaCover.MediaCover(MediaCoverTypes.Banner, "https://example.com/banner.jpg") };
            albumMetadata.Links = new List<Links> { new Links { Name = "updated", Url = "https://example.com/updated" } };
            albumMetadata.Genres = new List<string> { "Metal" };

            updated = _artistMetadataRepo.UpsertMany(new List<ArtistMetadata> { albumMetadata });

            updated.Should().BeTrue();

            var stored = AllStoredModels.Single(x => x.ForeignArtistId == existingMetadata.ForeignArtistId);
            stored.Overview.Should().Be(albumMetadata.Overview);
            stored.Images.Should().BeEquivalentTo(albumMetadata.Images);
            stored.Links.Should().BeEquivalentTo(albumMetadata.Links);
            stored.Genres.Should().BeEquivalentTo(albumMetadata.Genres);
        }
    }
}
