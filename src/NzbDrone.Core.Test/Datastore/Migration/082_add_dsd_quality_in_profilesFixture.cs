using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class add_dsd_quality_in_profilesFixture : MigrationTest<add_dsd_quality_in_profiles>
    {
        private string GenerateProfileItems(bool losslessAllowed, bool includeDsd = false)
        {
            var losslessItems = new List<object>
            {
                new { quality = Quality.FLAC.Id, allowed = losslessAllowed },
                new { quality = Quality.ALAC.Id, allowed = losslessAllowed },
                new { quality = Quality.FLAC_24.Id, allowed = losslessAllowed },
                new { quality = Quality.ALAC_24.Id, allowed = losslessAllowed }
            };

            if (includeDsd)
            {
                losslessItems.Add(new { quality = Quality.DSD.Id, allowed = losslessAllowed });
            }

            var items = new object[]
            {
                new { quality = Quality.Unknown.Id, allowed = false },
                new
                {
                    id = 1005,
                    name = "Lossless",
                    allowed = losslessAllowed,
                    items = losslessItems
                },
                new { quality = Quality.WAV.Id, allowed = false }
            };

            return items.ToJson();
        }

        [Test]
        public void should_add_dsd_to_allowed_lossless_group_after_alac_24()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("QualityProfiles").Row(new
                {
                    Name = "Lossless",
                    Cutoff = 1005,
                    Items = GenerateProfileItems(true),
                    UpgradeAllowed = true
                });
            });

            var profiles = db.Query<QualityProfile82>("SELECT \"Id\", \"Name\", \"Cutoff\", \"Items\" FROM \"QualityProfiles\"");
            var losslessGroup = profiles.First().Items.Single(i => i.Name == "Lossless");
            var alac24Index = losslessGroup.Items.FindIndex(i => i.Quality == Quality.ALAC_24.Id);

            losslessGroup.Items.Should().HaveCount(5);
            losslessGroup.Items[alac24Index + 1].Quality.Should().Be(Quality.DSD.Id);
            losslessGroup.Items[alac24Index + 1].Allowed.Should().BeTrue();
        }

        [Test]
        public void should_add_dsd_to_disallowed_lossless_group_after_alac_24()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("QualityProfiles").Row(new
                {
                    Name = "Standard",
                    Cutoff = Quality.Unknown.Id,
                    Items = GenerateProfileItems(false),
                    UpgradeAllowed = true
                });
            });

            var profiles = db.Query<QualityProfile82>("SELECT \"Id\", \"Name\", \"Cutoff\", \"Items\" FROM \"QualityProfiles\"");
            var losslessGroup = profiles.First().Items.Single(i => i.Name == "Lossless");
            var alac24Index = losslessGroup.Items.FindIndex(i => i.Quality == Quality.ALAC_24.Id);

            losslessGroup.Items.Should().HaveCount(5);
            losslessGroup.Items[alac24Index + 1].Quality.Should().Be(Quality.DSD.Id);
            losslessGroup.Items[alac24Index + 1].Allowed.Should().BeFalse();
        }

        [Test]
        public void should_append_dsd_when_alac_24_is_ungrouped()
        {
            var items = new object[]
            {
                new { quality = Quality.Unknown.Id, allowed = false },
                new { quality = Quality.ALAC_24.Id, allowed = true },
                new { quality = Quality.WAV.Id, allowed = false }
            }.ToJson();

            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("QualityProfiles").Row(new
                {
                    Name = "Custom",
                    Cutoff = Quality.ALAC_24.Id,
                    Items = items,
                    UpgradeAllowed = true
                });
            });

            var profiles = db.Query<QualityProfile82>("SELECT \"Id\", \"Name\", \"Cutoff\", \"Items\" FROM \"QualityProfiles\"");
            var profileItems = profiles.First().Items;

            profileItems.Should().HaveCount(4);
            profileItems.Last().Quality.Should().Be(Quality.DSD.Id);
            profileItems.Last().Allowed.Should().BeFalse();
        }

        [Test]
        public void should_not_duplicate_dsd_if_already_present()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("QualityProfiles").Row(new
                {
                    Name = "Lossless",
                    Cutoff = 1005,
                    Items = GenerateProfileItems(true, includeDsd: true),
                    UpgradeAllowed = true
                });
            });

            var profiles = db.Query<QualityProfile82>("SELECT \"Id\", \"Name\", \"Cutoff\", \"Items\" FROM \"QualityProfiles\"");
            var losslessGroup = profiles.First().Items.Single(i => i.Name == "Lossless");

            losslessGroup.Items.Count(i => i.Quality == Quality.DSD.Id).Should().Be(1);
        }
    }
}
