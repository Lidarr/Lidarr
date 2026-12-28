using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Indexers.Exceptions;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.IndexerTests.GazelleTests
{
    [TestFixture]
    public class GazelleBudgetServiceFixture : CoreTest
    {
        private const string DefaultBaseUrl = "https://orpheus.network";
        private const string DefaultEndpoints = "{\"endpoint\":\"endpoint\",\"alias\":[],\"cost\":500}," +
            "{\"endpoint\":\"index\",\"alias\":[],\"cost\":100}," +
            "{\"endpoint\":\"browse\",\"alias\":[],\"cost\":500}," +
            "{\"endpoint\":\"expensive\",\"alias\":[],\"cost\":1500}";
        private const string EmptySuccessResponse = "{\"status\":\"success\",\"response\":{\"results\":[]}}";

        private Mock<IHttpClient> _httpClientMock;
        private FakeGazelleBudgetService _service;

        [SetUp]
        public void Setup()
        {
            _httpClientMock = Mocker.GetMock<IHttpClient>();
            _service = new FakeGazelleBudgetService(_httpClientMock.Object, TestLogger);
        }

        [Test]
        public async Task should_probe_endpoint_catalog_and_observe_probe_info()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 1000, 60);
            var endpointCalls = 0;
            var probeRequest = (HttpRequest)null;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    probeRequest = r;
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            var request = CreateApiRequest("https://www.orpheus.network", "browse");
            request.Cookies["session"] = "cookie";
            request.Headers.Set("X-Custom", "value");

            var response = await _service.ExecuteAsync(request, "https://www.orpheus.network", "browse");

            response.Should().NotBeNull();
            endpointCalls.Should().Be(1);
            probeRequest.Method.Should().Be(HttpMethod.Get);
            probeRequest.Url.FullUri.Should().Be("https://www.orpheus.network/ajax.php?action=endpoint");
            probeRequest.Cookies.Should().ContainKey("session");
            probeRequest.Cookies["session"].Should().Be("cookie");
            probeRequest.Headers["X-Custom"].Should().Be("value");
            _service.Delays.Should().BeEmpty();

            _service.Now = _service.Now.AddSeconds(10);

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "expensive"), DefaultBaseUrl, "expensive");

            endpointCalls.Should().Be(1);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(51));
        }

        [Test]
        public async Task should_wait_until_window_renewal_when_balance_is_insufficient_for_cost()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 1000, 60);
            var browseResponse = "{\"status\":\"success\",\"response\":{\"results\":[]},\"info\":{\"balance\":100,\"ttl\":20}}";
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                if (browseCalls == 1)
                {
                    return CreateJsonResponse(r, browseResponse);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            _service.Delays.Should().BeEmpty();
            browseCalls.Should().Be(1);

            _service.Now = _service.Now.AddSeconds(5);

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            _service.Delays.Should().Equal(TimeSpan.FromSeconds(16));
            browseCalls.Should().Be(2);

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            _service.Delays.Should().Equal(TimeSpan.FromSeconds(16));
            browseCalls.Should().Be(3);
        }

        [Test]
        public async Task should_retry_on_429_after_retry_after_window()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var browseCalls = 0;
            var rateLimitBody = "{\"status\":\"failure\",\"error\":\"Rate limit exceeded\",\"response\":[],\"info\":{\"balance\":-500,\"ttl\":7}}";

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                if (browseCalls == 1)
                {
                    return CreateJsonResponse(r, rateLimitBody, (HttpStatusCode)429, "7");
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            var response = await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            browseCalls.Should().Be(2);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(8));
        }

        [Test]
        public async Task should_throw_too_many_requests_after_three_429_attempts()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var browseCalls = 0;
            var rateLimitBody = "{\"status\":\"failure\",\"error\":\"Rate limit exceeded\",\"response\":[],\"info\":{\"balance\":-500,\"ttl\":5}}";

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                return CreateJsonResponse(r, rateLimitBody, (HttpStatusCode)429, "5");
            });

            Func<Task> act = () => _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            var exception = await act.Should().ThrowAsync<TooManyRequestsException>();
            exception.Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(5));
            browseCalls.Should().Be(3);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(6));
        }

        [Test]
        public async Task should_fallback_to_request_window_when_endpoint_is_not_a_catalog()
        {
            var endpointCalls = 0;
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, "{\"status\":\"failure\",\"error\":\"Unknown action\",\"response\":[]}");
                }

                browseCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            for (var i = 0; i < 6; i++)
            {
                await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");
            }

            endpointCalls.Should().Be(1);
            browseCalls.Should().Be(6);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(10));
        }

        [Test]
        public async Task should_fallback_when_endpoint_returns_failure_json_without_catalog_array()
        {
            var endpointCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, "{\"status\":\"failure\",\"error\":\"Unknown action\",\"response\":{}}");
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");
            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            endpointCalls.Should().Be(1);
        }

        [Test]
        public async Task should_leave_budget_undecided_after_probe_timeout_and_retry_on_next_call()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var endpointCalls = 0;
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    if (endpointCalls == 1)
                    {
                        throw new TaskCanceledException("Timed out");
                    }

                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");
            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            endpointCalls.Should().Be(2);
            browseCalls.Should().Be(2);
            _service.Delays.Should().BeEmpty();
        }

        [Test]
        public async Task should_leave_budget_undecided_after_probe_server_error_and_retry_on_next_call()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var endpointCalls = 0;
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    if (endpointCalls == 1)
                    {
                        return CreateJsonResponse(r, "Server Error", HttpStatusCode.InternalServerError);
                    }

                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");
            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            endpointCalls.Should().Be(2);
            browseCalls.Should().Be(2);
            _service.Delays.Should().BeEmpty();
        }

        [Test]
        public async Task should_refuse_action_missing_from_catalog_without_sending_it()
        {
            var catalog = BuildCatalog("{\"endpoint\":\"index\",\"alias\":[],\"cost\":100}", 60000, 60);
            var executedUrls = new List<string>();

            SetupHttpClient(r =>
            {
                executedUrls.Add(r.Url.FullUri);
                return CreateJsonResponse(r, catalog);
            });

            Func<Task> act = () => _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            await act.Should().ThrowAsync<IndexerException>().WithMessage("*browse*");
            executedUrls.Should().HaveCount(1);
            executedUrls[0].Should().Be("https://orpheus.network/ajax.php?action=endpoint");
        }

        [Test]
        public async Task should_match_action_using_catalog_aliases_and_ignore_case()
        {
            var catalog = BuildCatalog("{\"endpoint\":\"Browse\",\"alias\":[\"TORRENTS\"],\"cost\":100}", 60000, 60);

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "torrents"), DefaultBaseUrl, "torrents");
            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "BROWSE");

            _service.Delays.Should().BeEmpty();
        }

        [Test]
        public async Task should_share_budget_state_across_subdomains_of_same_domain()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 400, 60);
            var endpointCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest("https://www.orpheus.network", "index"), "https://www.orpheus.network", "index");

            _service.Now = _service.Now.AddSeconds(10);

            await _service.ExecuteAsync(CreateApiRequest("https://orpheus.network", "browse"), "https://orpheus.network", "browse");

            endpointCalls.Should().Be(1);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(51));
        }

        [Test]
        public async Task should_not_share_budget_state_between_different_ip_hosts()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var endpointCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest("http://127.0.0.1:1234", "index"), "http://127.0.0.1:1234", "index");
            await _service.ExecuteAsync(CreateApiRequest("http://10.0.0.1:1234", "index"), "http://10.0.0.1:1234", "index");

            endpointCalls.Should().Be(2);
        }

        [Test]
        public async Task should_retry_endpoint_probe_on_429_and_enter_budget_mode()
        {
            var catalogWithoutInfo = "{\"status\":\"success\",\"response\":[" + DefaultEndpoints + "]}";
            var rateLimitBody = "{\"status\":\"failure\",\"error\":\"Rate limit exceeded\",\"response\":[],\"info\":{\"balance\":100,\"ttl\":20}}";
            var endpointCalls = 0;
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    if (endpointCalls == 1)
                    {
                        return CreateJsonResponse(r, rateLimitBody, (HttpStatusCode)429, "7");
                    }

                    return CreateJsonResponse(r, catalogWithoutInfo);
                }

                browseCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            endpointCalls.Should().Be(2);
            browseCalls.Should().Be(1);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(13));
        }

        [Test]
        public async Task should_not_settle_no_budget_when_endpoint_probe_exhausts_429_retries()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 60000, 60);
            var rateLimitBody = "{\"status\":\"failure\",\"error\":\"Rate limit exceeded\",\"response\":[],\"info\":{\"balance\":-500,\"ttl\":5}}";
            var endpointCalls = 0;
            var browseCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    if (endpointCalls <= 3)
                    {
                        return CreateJsonResponse(r, rateLimitBody, (HttpStatusCode)429, "5");
                    }

                    return CreateJsonResponse(r, catalog);
                }

                browseCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            Func<Task> act = () => _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            var exception = await act.Should().ThrowAsync<TooManyRequestsException>();
            exception.Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(5));
            endpointCalls.Should().Be(3);
            browseCalls.Should().Be(0);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(6));

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "browse"), DefaultBaseUrl, "browse");

            endpointCalls.Should().Be(4);
            browseCalls.Should().Be(1);
        }

        [Test]
        public async Task should_wait_for_budget_before_refreshing_expired_catalog_probe()
        {
            var initialCatalog = BuildCatalog(DefaultEndpoints, 400, 7200);
            var refreshedCatalog = BuildCatalog(DefaultEndpoints, 1000, 60);
            var endpointCalls = 0;
            var probeTimes = new List<DateTime>();
            var actionCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    probeTimes.Add(_service.Now);
                    return CreateJsonResponse(r, endpointCalls == 1 ? initialCatalog : refreshedCatalog);
                }

                actionCalls++;
                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "index"), DefaultBaseUrl, "index");

            _service.Delays.Should().BeEmpty();
            endpointCalls.Should().Be(1);

            _service.Now = _service.Now.AddHours(1);

            await _service.ExecuteAsync(CreateApiRequest(DefaultBaseUrl, "index"), DefaultBaseUrl, "index");

            endpointCalls.Should().Be(2);
            actionCalls.Should().Be(2);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(3601));
            probeTimes[1].Should().Be(probeTimes[0].AddHours(1).AddSeconds(3601));
        }

        [Test]
        public async Task should_not_share_budget_state_between_different_multi_label_public_suffix_domains()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 1000, 60);
            var endpointCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest("https://a.co.uk", "index"), "https://a.co.uk", "index");
            await _service.ExecuteAsync(CreateApiRequest("https://b.co.uk", "index"), "https://b.co.uk", "index");

            endpointCalls.Should().Be(2);
        }

        [Test]
        public async Task should_share_budget_state_across_subdomains_of_multi_label_public_suffix_domain()
        {
            var catalog = BuildCatalog(DefaultEndpoints, 400, 60);
            var endpointCalls = 0;

            SetupHttpClient(r =>
            {
                if (r.Url.FullUri.Contains("action=endpoint"))
                {
                    endpointCalls++;
                    return CreateJsonResponse(r, catalog);
                }

                return CreateJsonResponse(r, EmptySuccessResponse);
            });

            await _service.ExecuteAsync(CreateApiRequest("https://www.a.co.uk", "index"), "https://www.a.co.uk", "index");

            _service.Now = _service.Now.AddSeconds(10);

            await _service.ExecuteAsync(CreateApiRequest("https://foo.a.co.uk", "browse"), "https://foo.a.co.uk", "browse");

            endpointCalls.Should().Be(1);
            _service.Delays.Should().Equal(TimeSpan.FromSeconds(51));
        }

        private void SetupHttpClient(Func<HttpRequest, HttpResponse> handler)
        {
            _httpClientMock
                .Setup(x => x.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) => Task.FromResult(handler(r)));
        }

        private static HttpRequest CreateApiRequest(string baseUrl, string action)
        {
            return new HttpRequest($"{baseUrl.TrimEnd('/')}/ajax.php?action={action}&searchstr=", HttpAccept.Json);
        }

        private static HttpResponse CreateJsonResponse(HttpRequest request, string content, HttpStatusCode statusCode = HttpStatusCode.OK, string retryAfter = null)
        {
            var headers = new HttpHeader { ContentType = "application/json" };
            if (retryAfter != null)
            {
                headers.Set("Retry-After", retryAfter);
            }

            return new HttpResponse(request, headers, content, statusCode);
        }

        private static string BuildCatalog(string endpoints, int balance, int ttl)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"status\":\"success\",\"response\":[{0}],\"info\":{{\"balance\":{1},\"ttl\":{2},\"total\":60000,\"overshoot\":0}}}}",
                endpoints,
                balance,
                ttl);
        }
    }
}
