using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(083)]
    public class add_on_album_file_delete_for_upgrade : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Notifications").AddColumn("OnAlbumFileDeleteForUpgrade").AsBoolean().NotNullable().WithDefaultValue(true);
        }
    }
}
