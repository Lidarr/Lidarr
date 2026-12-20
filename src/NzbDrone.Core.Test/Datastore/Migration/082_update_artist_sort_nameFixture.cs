using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class update_artist_sort_nameFixture : MigrationTest<update_artist_sort_name>
    {
        [TestCase("The Beatles", "beatles")]
        [TestCase("The The", "the")]
        [TestCase("Of Monsters and Men", "of monsters and men")]
        [TestCase("R.E.M.", "rem")]
        public void should_update_artist_sort_name(string name, string expected)
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("ArtistMetadata").Row(new
                {
                    ForeignArtistId = "1",
                    Name = name,
                    Status = 1,
                    Images = "[]"
                });

                c.Insert.IntoTable("Artists").Row(new
                {
                    ArtistMetadataId = 1,
                    CleanName = "artist",
                    Path = "/music/artist".AsOsAgnostic(),
                    Monitored = true,
                    MonitorNewItems = 0,
                    QualityProfileId = 1,
                    MetadataProfileId = 1,
                    SortName = "old sort name"
                });
            });

            var artists = db.Query("SELECT \"SortName\" FROM \"Artists\"");

            artists.Should().HaveCount(1);
            artists.First()["SortName"].Should().Be(expected);
        }
    }
}
