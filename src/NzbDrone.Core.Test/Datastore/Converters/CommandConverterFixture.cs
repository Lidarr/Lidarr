using System.Collections.Generic;
using System.Data.SQLite;
using System.Threading;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Converters;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Music.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Converters
{
    [TestFixture]
    public class CommandConverterFixture : CoreTest<CommandConverter>
    {
        private SQLiteParameter _param;

        [SetUp]
        public void Setup()
        {
            _param = new SQLiteParameter();
        }

        [Test]
        public void should_return_json_string_when_saving_boolean_to_db()
        {
            var command = new RefreshArtistCommand();

            Subject.SetValue(_param, command);
            _param.Value.Should().BeOfType<string>();
        }

        [Test]
        public void should_return_null_for_null_value_when_saving_to_db()
        {
            Subject.SetValue(_param, null);
            _param.Value.Should().BeNull();
        }

        [Test]
        public void should_return_command_when_getting_json_from_db()
        {
            var data = "{\"name\": \"RefreshArtist\"}";

            Subject.Parse(data).Should().BeOfType<RefreshArtistCommand>();
        }

        [Test]
        public void should_return_unknown_command_when_getting_json_from_db()
        {
            var data = "{\"name\": \"EnsureMediaCovers\"}";

            Subject.Parse(data).Should().BeOfType<UnknownCommand>();
        }

        [Test]
        public void should_return_null_for_null_value_when_getting_from_db()
        {
            Subject.Parse(null).Should().BeNull();
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void should_round_trip_album_search_origin(bool conditional, bool manual)
        {
            var command = new AlbumSearchCommand(new List<int> { 1001 })
            {
                IsConditionalSearch = conditional,
                IsManualConditionalSearch = manual
            };

            Subject.SetValue(_param, command);
            var restored = (AlbumSearchCommand)Subject.Parse(_param.Value);

            restored.AlbumIds.Should().Equal(1001);
            restored.IsConditionalSearch.Should().Be(conditional);
            restored.IsManualConditionalSearch.Should().Be(manual);
        }

        [Test]
        public void should_restore_legacy_album_search_as_native()
        {
            var data = "{\"name\": \"AlbumSearch\", \"albumIds\": [1001]}";
            var restored = (AlbumSearchCommand)Subject.Parse(data);

            restored.AlbumIds.Should().Equal(1001);
            restored.IsConditionalSearch.Should().BeFalse();
            restored.IsManualConditionalSearch.Should().BeFalse();
        }

        [Test]
        public void should_not_persist_transient_shutdown_token()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var command = new AlbumSearchCommand(new List<int> { 1001 })
            {
                IsConditionalSearch = true,
                CoordinationCancellationToken = cancellation.Token
            };

            Subject.SetValue(_param, command);
            var restored = (AlbumSearchCommand)Subject.Parse(_param.Value);
            restored.IsConditionalSearch.Should().BeTrue();
            restored.CoordinationCancellationToken.CanBeCanceled.Should().BeFalse();
        }
    }
}
