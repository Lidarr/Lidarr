using System.Collections.Generic;
using System.Data.SQLite;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Converters;
using NzbDrone.Core.Music;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Converters
{
    [TestFixture]
    public class LinksConverterFixture : CoreTest<LinksConverter>
    {
        private SQLiteParameter _param;

        [SetUp]
        public void Setup()
        {
            _param = new SQLiteParameter();
        }

        [Test]
        public void should_return_empty_list_for_invalid_json()
        {
            var result = Subject.Parse("[{\"url\":\"https://example.com\"},\"url\":\"https://corrupt.example.com\"]");

            result.Should().BeEmpty();
        }

        [Test]
        public void should_read_null_links_as_empty_list()
        {
            Subject.SetValue(_param, null);
            var result = Subject.Parse((string)_param.Value);

            result.Should().BeEmpty();
        }

        [Test]
        public void should_sanitize_control_characters_and_invalid_surrogates_when_saving()
        {
            var links = new List<Links>
            {
                new()
                {
                    Url = "https://example.com/\u0000\ud800x",
                    Name = "official\nsite\udc00"
                }
            };

            Subject.SetValue(_param, links);
            var result = Subject.Parse((string)_param.Value);

            result.Should().ContainSingle();
            result[0].Url.Should().Be("https://example.com/x");
            result[0].Name.Should().Be("officialsite");
        }

        [Test]
        public void should_preserve_valid_unicode_when_saving()
        {
            var links = new List<Links>
            {
                new()
                {
                    Url = "https://example.com/\U0001F3B5",
                    Name = "music \U0001F3B5"
                }
            };

            Subject.SetValue(_param, links);
            var result = Subject.Parse((string)_param.Value);

            result.Should().BeEquivalentTo(links);
        }
    }
}
