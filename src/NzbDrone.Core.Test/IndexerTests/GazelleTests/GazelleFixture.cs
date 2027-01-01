using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Gazelle;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.IndexerTests.GazelleTests
{
    [TestFixture]
    public class GazelleFixture : CoreTest<Gazelle>
    {
        [SetUp]
        public void Setup()
        {
            Subject.Definition = new IndexerDefinition()
            {
                Name = "Gazelle",
                Settings = new GazelleSettings
                {
                    Username = "user",
                    Password = "pass",
                    BaseUrl = "http://someurl.ch"
                }
            };
        }

        [Test]
        public async Task should_parse_recent_feed_from_gazelle()
        {
            var recentFeed = ReadAllText(@"Files/Indexers/Gazelle/Gazelle.json");
            var indexFeed = ReadAllText(@"Files/Indexers/Gazelle/GazelleIndex.json");

            Mocker.GetMock<IHttpClient>()
                .Setup(o => o.ExecuteAsync(It.Is<HttpRequest>(v => v.Method == HttpMethod.Get && v.Url.FullUri.Contains("ajax.php?action=browse"))))
                .ReturnsAsync((HttpRequest r) => new HttpResponse(r, new HttpHeader { ContentType = "application/json" }, recentFeed));

            Mocker.GetMock<IHttpClient>()
                .Setup(o => o.ExecuteAsync(It.Is<HttpRequest>(v => v.Method == HttpMethod.Post && v.Url.FullUri.Contains("ajax.php?action=index"))))
                .ReturnsAsync((HttpRequest r) => new HttpResponse(r, new HttpHeader(), indexFeed));

            Mocker.GetMock<IHttpClient>()
                .Setup(o => o.ExecuteAsync(It.Is<HttpRequest>(v => v.Method == HttpMethod.Post && v.Url.FullUri.Contains("login.php"))))
                .ReturnsAsync((HttpRequest r) => new HttpResponse(r, new HttpHeader(), indexFeed));

            var releases = await Subject.FetchRecent();

            releases.Should().HaveCount(4);

            var releaseInfo = releases.First();

            releaseInfo.Title.Should().Be("Shania Twain - Shania Twain (1993) [FLAC 24bit Lossless] [WEB]");
            releaseInfo.DownloadProtocol.Should().Be(nameof(TorrentDownloadProtocol));
            releaseInfo.DownloadUrl.Should()
                .Be("http://someurl.ch/torrents.php?action=download&id=1541452&authkey=redacted&torrent_pass=redacted");
            releaseInfo.InfoUrl.Should().Be("http://someurl.ch/torrents.php?id=106951&torrentid=1541452");
            releaseInfo.CommentUrl.Should().Be(null);
            releaseInfo.Indexer.Should().Be(Subject.Definition.Name);
            releaseInfo.PublishDate.Should().Be(DateTime.Parse("2017-12-11 00:17:53"));
            releaseInfo.Size.Should().Be(653734702);
        }

        [Test]
        public async Task should_not_use_budget_pacer_when_disabled()
        {
            var recentFeed = ReadAllText(@"Files/Indexers/Gazelle/Gazelle.json");
            var indexFeed = ReadAllText(@"Files/Indexers/Gazelle/GazelleIndex.json");
            var requests = new List<HttpRequest>();

            Mocker.GetMock<IHttpClient>()
                .Setup(o => o.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) =>
                {
                    requests.Add(r);

                    if (r.Url.FullUri.Contains("action=browse"))
                    {
                        return Task.FromResult(new HttpResponse(r, new HttpHeader { ContentType = "application/json" }, recentFeed));
                    }

                    return Task.FromResult(new HttpResponse(r, new HttpHeader(), indexFeed));
                });

            var releases = await Subject.FetchRecent();

            releases.Should().HaveCount(4);
            requests.Should().NotContain(r => r.Url.FullUri.Contains("action=endpoint"));

            var browseRequest = requests.Single(r => r.Url.FullUri.Contains("action=browse"));
            browseRequest.RateLimit.Should().Be(TimeSpan.FromSeconds(3));
            browseRequest.RateLimitKey.Should().Be(Subject.Definition.Id.ToString());

            Mocker.GetMock<IGazelleBudgetService>()
                .Verify(v => v.ExecuteAsync(It.IsAny<HttpRequest>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }
    }
}
