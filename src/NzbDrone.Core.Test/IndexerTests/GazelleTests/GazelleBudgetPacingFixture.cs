using System;
using System.Collections.Generic;
using System.Linq;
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
    public class GazelleBudgetPacingFixture : CoreTest<Gazelle>
    {
        private const string Catalog = "{\"status\":\"success\",\"response\":[" +
            "{\"endpoint\":\"endpoint\",\"alias\":[],\"cost\":500}," +
            "{\"endpoint\":\"index\",\"alias\":[],\"cost\":100}," +
            "{\"endpoint\":\"browse\",\"alias\":[],\"cost\":200}" +
            "],\"info\":{\"balance\":60000,\"ttl\":60,\"total\":60000,\"overshoot\":0}}";

        private Mock<IHttpClient> _httpClientMock;

        [SetUp]
        public void Setup()
        {
            _httpClientMock = Mocker.GetMock<IHttpClient>();
            var budgetService = new FakeGazelleBudgetService(_httpClientMock.Object, TestLogger);
            Mocker.SetConstant<IGazelleBudgetService>(budgetService);

            Subject.Definition = new IndexerDefinition
            {
                Id = 1,
                Name = "Orpheus Network",
                Settings = new GazelleSettings
                {
                    BaseUrl = "https://orpheus.network",
                    Username = "user",
                    Password = "pass",
                    UseApiBudgetPacing = true
                }
            };
        }

        [Test]
        public async Task should_route_index_browse_and_endpoint_through_budget_pacer()
        {
            var recentFeed = ReadAllText(@"Files/Indexers/Gazelle/Gazelle.json");
            var indexFeed = ReadAllText(@"Files/Indexers/Gazelle/GazelleIndex.json");
            var requests = new List<HttpRequest>();

            _httpClientMock
                .Setup(o => o.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) =>
                {
                    requests.Add(r);

                    if (r.Url.FullUri.Contains("action=endpoint"))
                    {
                        return Task.FromResult(new HttpResponse(r, new HttpHeader { ContentType = "application/json" }, Catalog));
                    }

                    if (r.Url.FullUri.Contains("action=browse"))
                    {
                        return Task.FromResult(new HttpResponse(r, new HttpHeader { ContentType = "application/json" }, recentFeed));
                    }

                    return Task.FromResult(new HttpResponse(r, new HttpHeader(), indexFeed));
                });

            var releases = await Subject.FetchRecent();

            releases.Should().HaveCount(4);
            requests.Select(r => r.Url.FullUri).Should().HaveCount(4);
            requests[0].Url.FullUri.Should().Contain("login.php");
            requests[1].Url.FullUri.Should().Be("https://orpheus.network/ajax.php?action=endpoint");
            requests[2].Url.FullUri.Should().Contain("ajax.php?action=index");
            requests[3].Url.FullUri.Should().Contain("ajax.php?action=browse");
            requests.Skip(1).Should().OnlyContain(r => r.RateLimit == TimeSpan.Zero && r.RateLimitKey == null);
        }
    }
}
