using System.Collections.Generic;
using System.Data;
using Dapper;
using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(082)]
    public class update_artist_sort_name : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Execute.WithConnection(UpdateSortNames);
        }

        private void UpdateSortNames(IDbConnection conn, IDbTransaction tran)
        {
            var updatedArtists = new List<object>();

            using (var selectCommand = conn.CreateCommand())
            {
                selectCommand.Transaction = tran;
                selectCommand.CommandText = "SELECT \"Artists\".\"Id\", \"ArtistMetadata\".\"Name\" FROM \"Artists\" JOIN \"ArtistMetadata\" ON \"Artists\".\"ArtistMetadataId\" = \"ArtistMetadata\".\"Id\"";

                using var reader = selectCommand.ExecuteReader();

                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var name = reader.GetString(1);

                    updatedArtists.Add(new
                    {
                        Id = id,
                        SortName = Parser.Parser.NormalizeTitle(name)
                    });
                }
            }

            var updateSql = "UPDATE \"Artists\" SET \"SortName\" = @SortName WHERE \"Id\" = @Id";
            conn.Execute(updateSql, updatedArtists, transaction: tran);
        }
    }
}
