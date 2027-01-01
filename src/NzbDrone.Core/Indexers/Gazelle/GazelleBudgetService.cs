using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Indexers.Exceptions;

namespace NzbDrone.Core.Indexers.Gazelle
{
    public interface IGazelleBudgetService
    {
        Task<HttpResponse> ExecuteAsync(HttpRequest request, string baseUrl, string action);
    }

    public class GazelleBudgetService : IGazelleBudgetService
    {
        private const int MaxAttempts = 3;
        private const int FallbackMaxRequests = 5;

        private static readonly TimeSpan CatalogCacheDuration = TimeSpan.FromHours(1);
        private static readonly TimeSpan WindowRenewalMargin = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan RetryAfterMargin = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan FallbackWindow = TimeSpan.FromSeconds(10);
        private static readonly HashSet<string> MultiLabelPublicSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "co.uk", "org.uk", "me.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk", "ac.uk", "gov.uk", "nhs.uk", "police.uk",
            "com.au", "net.au", "org.au", "edu.au", "gov.au", "asn.au", "id.au",
            "co.nz", "net.nz", "org.nz", "govt.nz", "ac.nz", "school.nz", "geek.nz", "gen.nz", "kiwi.nz", "maori.nz",
            "co.jp", "ne.jp", "or.jp", "ac.jp", "go.jp", "ed.jp", "gr.jp", "lg.jp", "ad.jp",
            "com.br", "net.br", "org.br", "gov.br", "edu.br", "mil.br", "art.br", "blog.br",
            "com.cn", "net.cn", "org.cn", "gov.cn", "edu.cn", "ac.cn",
            "com.hk", "net.hk", "org.hk", "edu.hk", "gov.hk", "idv.hk",
            "com.tw", "net.tw", "org.tw", "edu.tw", "gov.tw", "idv.tw",
            "com.sg", "net.sg", "org.sg", "edu.sg", "gov.sg",
            "co.in", "net.in", "org.in", "firm.in", "gen.in", "ind.in", "ac.in", "edu.in", "gov.in", "res.in",
            "co.kr", "ne.kr", "or.kr", "re.kr", "pe.kr", "go.kr", "mil.kr", "ac.kr", "hs.kr", "ms.kr", "es.kr", "sc.kr", "kg.kr",
            "co.za", "org.za", "net.za", "gov.za", "ac.za", "edu.za", "web.za",
            "com.mx", "org.mx", "net.mx", "edu.mx", "gob.mx",
            "com.ar", "net.ar", "org.ar", "gov.ar", "edu.ar", "gob.ar",
            "com.co", "net.co", "org.co", "gov.co", "edu.co",
            "com.tr", "net.tr", "org.tr", "gov.tr", "edu.tr", "gen.tr", "biz.tr", "info.tr", "av.tr", "dr.tr", "bel.tr", "pol.tr", "kep.tr",
            "co.il", "org.il", "net.il", "ac.il", "gov.il", "muni.il", "idf.il",
            "co.id", "net.id", "org.id", "ac.id", "go.id", "mil.id", "web.id", "sch.id",
            "co.th", "ac.th", "go.th", "in.th", "mi.th", "net.th", "or.th",
            "com.my", "net.my", "org.my", "edu.my", "gov.my",
            "com.ph", "net.ph", "org.ph", "edu.ph", "gov.ph",
            "com.vn", "net.vn", "org.vn", "edu.vn", "gov.vn", "biz.vn", "info.vn", "name.vn",
            "com.ua", "net.ua", "org.ua", "gov.ua", "edu.ua", "in.ua",
            "com.pl", "net.pl", "org.pl", "info.pl", "biz.pl",
            "com.ru", "net.ru", "org.ru",
            "com.pk", "net.pk", "org.pk", "edu.pk", "gov.pk",
            "com.bd", "net.bd", "org.bd", "edu.bd", "gov.bd",
            "com.ng", "net.ng", "org.ng", "edu.ng", "gov.ng",
            "co.ke", "or.ke", "ne.ke", "go.ke", "ac.ke", "sc.ke",
            "com.eg", "net.eg", "org.eg", "edu.eg", "gov.eg",
            "com.sa", "net.sa", "org.sa", "edu.sa", "gov.sa", "med.sa", "pub.sa",
            "co.ae", "net.ae", "org.ae", "gov.ae", "ac.ae", "sch.ae",
            "com.qa", "net.qa", "org.qa", "edu.qa", "gov.qa",
            "com.es", "nom.es", "org.es", "gob.es", "edu.es",
            "com.pt", "org.pt", "gov.pt", "edu.pt", "net.pt",
            "com.gr", "net.gr", "org.gr", "edu.gr", "gov.gr",
            "com.ro", "org.ro", "tm.ro", "nt.ro", "nom.ro", "info.ro",
            "co.rs", "org.rs", "edu.rs", "ac.rs", "gov.rs", "in.rs",
            "co.at", "or.at", "ac.at", "gv.at",
            "com.fr", "asso.fr", "nom.fr", "prd.fr", "tm.fr", "gouv.fr"
        };

        private readonly IHttpClient _httpClient;
        private readonly Logger _logger;
        private readonly ConcurrentDictionary<string, DomainState> _domainStates = new ConcurrentDictionary<string, DomainState>(StringComparer.OrdinalIgnoreCase);

        public GazelleBudgetService(IHttpClient httpClient, Logger logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<HttpResponse> ExecuteAsync(HttpRequest request, string baseUrl, string action)
        {
            var domain = NormalizeDomain(baseUrl);
            var state = _domainStates.GetOrAdd(domain, _ => new DomainState());

            await state.SyncRoot.WaitAsync();
            try
            {
                var now = UtcNow;

                var shouldProbe = state.Mode == BudgetMode.Unknown ||
                    (state.Mode == BudgetMode.Budget && (!state.CatalogExpiresAt.HasValue || now >= state.CatalogExpiresAt.Value));

                if (shouldProbe)
                {
                    if (state.Mode == BudgetMode.Budget && TryGetCost(state, "endpoint", out var probeCost))
                    {
                        await WaitForBudgetAsync(state, probeCost);
                    }

                    await ProbeAsync(state, baseUrl, request);
                }

                if (state.Mode == BudgetMode.Budget)
                {
                    if (!TryGetCost(state, action, out var cost))
                    {
                        throw new IndexerException((IndexerResponse)null, $"Gazelle API action '{action}' is not present in the credit cost catalog for {domain}.");
                    }

                    await WaitForBudgetAsync(state, cost);
                }
                else
                {
                    await WaitForFallbackWindowAsync(state);
                }

                return await SendWithRetriesAsync(state, request);
            }
            finally
            {
                state.SyncRoot.Release();
            }
        }

        protected virtual DateTime UtcNow => DateTime.UtcNow;

        protected virtual Task DelayAsync(TimeSpan delay)
        {
            return Task.Delay(delay);
        }

        private async Task ProbeAsync(DomainState state, string baseUrl, HttpRequest triggeringRequest)
        {
            var probeRequest = BuildProbeRequest(baseUrl, triggeringRequest);
            HttpResponse response = null;

            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                try
                {
                    var originalSuppressHttpError = probeRequest.SuppressHttpError;
                    try
                    {
                        probeRequest.SuppressHttpError = true;
                        response = await _httpClient.ExecuteAsync(probeRequest);
                    }
                    finally
                    {
                        probeRequest.SuppressHttpError = originalSuppressHttpError;
                    }
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Gazelle credit budget endpoint probe failed for {0}", baseUrl);
                    return;
                }

                if (response == null)
                {
                    _logger.Debug("Gazelle credit budget endpoint probe for {0} returned no response", baseUrl);
                    return;
                }

                if ((int)response.StatusCode == 429)
                {
                    ObserveInfo(state, response.Content);

                    var tooManyRequests = new TooManyRequestsException(probeRequest, response);
                    if (attempt == MaxAttempts)
                    {
                        throw tooManyRequests;
                    }

                    var delay = GetRetryDelay(tooManyRequests, response.Content);
                    _logger.Debug("Gazelle API rate limit reached while probing credits for {0}, retrying in {1}", baseUrl, delay);
                    await DelayAsync(delay);
                    continue;
                }

                break;
            }

            if (response.HasHttpServerError)
            {
                _logger.Debug("Gazelle credit budget endpoint probe for {0} failed with status {1}", baseUrl, response.StatusCode);
                return;
            }

            if (!TryParse<GazelleBudgetInfoResponse>(response.Content, out var budgetResponse))
            {
                _logger.Debug("Gazelle credit budget endpoint probe for {0} did not return valid JSON", baseUrl);
                return;
            }

            ApplyInfo(state, budgetResponse.Info);

            var isCatalog = TryParse<GazelleEndpointCatalogResponse>(response.Content, out var catalogResponse) &&
                catalogResponse.Response != null &&
                catalogResponse.Response.Count > 0 &&
                !string.Equals(catalogResponse.Status, "failure", StringComparison.OrdinalIgnoreCase);

            if (isCatalog)
            {
                state.Mode = BudgetMode.Budget;
                state.Catalog = BuildCatalog(catalogResponse.Response);
                state.CatalogExpiresAt = UtcNow.Add(CatalogCacheDuration);
                state.FallbackRequests.Clear();

                _logger.Debug("Gazelle credit budget pacing enabled for {0} with {1} catalog endpoints", NormalizeDomain(baseUrl), state.Catalog.Count);
            }
            else
            {
                state.Mode = BudgetMode.NoBudget;
                state.Catalog = null;
                state.CatalogExpiresAt = null;

                _logger.Debug("Gazelle credit budget not available for {0}, using request window pacing", NormalizeDomain(baseUrl));
            }
        }

        private async Task WaitForBudgetAsync(DomainState state, decimal cost)
        {
            var now = UtcNow;

            if (state.Balance.HasValue && state.RenewsAt.HasValue && now >= state.RenewsAt.Value)
            {
                state.Balance = null;
                state.RenewsAt = null;
            }

            if (!state.Balance.HasValue || !state.RenewsAt.HasValue)
            {
                return;
            }

            if (state.Balance.Value - cost < 0)
            {
                var delay = state.RenewsAt.Value - now + WindowRenewalMargin;
                if (delay > TimeSpan.Zero)
                {
                    _logger.Debug("Gazelle API credit balance {0} is insufficient for cost {1}, waiting {2} for window renewal", state.Balance.Value, cost, delay);
                    await DelayAsync(delay);
                }

                state.Balance = null;
                state.RenewsAt = null;
            }
        }

        private async Task WaitForFallbackWindowAsync(DomainState state)
        {
            while (true)
            {
                var now = UtcNow;

                while (state.FallbackRequests.Count > 0 && now - state.FallbackRequests.Peek() >= FallbackWindow)
                {
                    state.FallbackRequests.Dequeue();
                }

                if (state.FallbackRequests.Count < FallbackMaxRequests)
                {
                    state.FallbackRequests.Enqueue(now);
                    return;
                }

                var delay = state.FallbackRequests.Peek() + FallbackWindow - now;
                _logger.Debug("Gazelle API request window reached, waiting {0}", delay);
                await DelayAsync(delay);
            }
        }

        private async Task<HttpResponse> SendWithRetriesAsync(DomainState state, HttpRequest request)
        {
            var originalSuppressHttpError = request.SuppressHttpError;

            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                HttpResponse response;
                try
                {
                    request.SuppressHttpError = true;
                    response = await _httpClient.ExecuteAsync(request);
                }
                finally
                {
                    request.SuppressHttpError = originalSuppressHttpError;
                }

                if (response == null)
                {
                    throw new InvalidOperationException("Gazelle API request returned no response.");
                }

                if ((int)response.StatusCode == 429)
                {
                    ObserveInfo(state, response.Content);

                    var tooManyRequests = new TooManyRequestsException(request, response);
                    var isSuppressed = originalSuppressHttpError ||
                        (request.SuppressHttpErrorStatusCodes != null && request.SuppressHttpErrorStatusCodes.Contains(response.StatusCode));

                    if (attempt == MaxAttempts)
                    {
                        if (isSuppressed)
                        {
                            return response;
                        }

                        throw tooManyRequests;
                    }

                    var delay = GetRetryDelay(tooManyRequests, response.Content);
                    _logger.Debug("Gazelle API rate limit reached for {0}, retrying in {1}", request.Url, delay);
                    await DelayAsync(delay);

                    state.Balance = null;
                    state.RenewsAt = null;
                    continue;
                }

                ObserveInfo(state, response.Content);

                if (response.HasHttpError && !originalSuppressHttpError &&
                    (request.SuppressHttpErrorStatusCodes == null || !request.SuppressHttpErrorStatusCodes.Contains(response.StatusCode)))
                {
                    throw new HttpException(request, response);
                }

                return response;
            }

            throw new InvalidOperationException("Unexpected Gazelle API retry state.");
        }

        private static bool TryGetCost(DomainState state, string action, out decimal cost)
        {
            cost = 0;

            if (state.Catalog == null || action.IsNullOrWhiteSpace())
            {
                return false;
            }

            return state.Catalog.TryGetValue(action.Trim(), out cost);
        }

        private static Dictionary<string, decimal> BuildCatalog(IEnumerable<GazelleEndpoint> endpoints)
        {
            var catalog = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            foreach (var endpoint in endpoints)
            {
                if (endpoint == null || endpoint.Endpoint.IsNullOrWhiteSpace())
                {
                    continue;
                }

                catalog[endpoint.Endpoint.Trim()] = endpoint.Cost;

                if (endpoint.Alias == null)
                {
                    continue;
                }

                foreach (var alias in endpoint.Alias)
                {
                    if (alias.IsNotNullOrWhiteSpace())
                    {
                        catalog[alias.Trim()] = endpoint.Cost;
                    }
                }
            }

            return catalog;
        }

        private static HttpRequest BuildProbeRequest(string baseUrl, HttpRequest triggeringRequest)
        {
            var builder = new HttpRequestBuilder(baseUrl.Trim().TrimEnd('/'))
            {
                LogResponseContent = true,
                Method = HttpMethod.Get
            };

            builder.Resource("ajax.php?action=endpoint");

            foreach (var cookie in triggeringRequest.Cookies)
            {
                builder.SetCookie(cookie.Key, cookie.Value);
            }

            foreach (var header in triggeringRequest.Headers)
            {
                if (header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                builder.SetHeader(header.Key, header.Value);
            }

            return builder.Accept(HttpAccept.Json).Build();
        }

        private static string NormalizeDomain(string baseUrl)
        {
            if (baseUrl.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var trimmed = baseUrl.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            {
                var host = uri.Host.ToLowerInvariant().TrimEnd('.');
                var ipCandidate = host.Trim('[', ']');

                if (IPAddress.TryParse(ipCandidate, out _))
                {
                    return ipCandidate;
                }

                var labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
                if (labels.Length <= 2)
                {
                    return host;
                }

                var suffix = labels[^2] + "." + labels[^1];
                if (MultiLabelPublicSuffixes.Contains(suffix))
                {
                    return labels.Length == 3 ? host : labels[^3] + "." + labels[^2] + "." + labels[^1];
                }

                return suffix;
            }

            return trimmed.TrimEnd('/').ToLowerInvariant();
        }

        private TimeSpan GetRetryDelay(TooManyRequestsException tooManyRequests, string content)
        {
            var retryAfter = tooManyRequests.RetryAfter;
            if (retryAfter <= TimeSpan.Zero)
            {
                var info = TryParseInfo(content);
                if (info?.Ttl != null && info.Ttl.Value > 0)
                {
                    retryAfter = TimeSpan.FromSeconds(info.Ttl.Value);
                }
            }

            return retryAfter + RetryAfterMargin;
        }

        private void ObserveInfo(DomainState state, string content)
        {
            ApplyInfo(state, TryParseInfo(content));
        }

        private GazelleBudgetInfo TryParseInfo(string content)
        {
            if (TryParse<GazelleBudgetInfoResponse>(content, out var response))
            {
                return response.Info;
            }

            return null;
        }

        private void ApplyInfo(DomainState state, GazelleBudgetInfo info)
        {
            if (info == null)
            {
                return;
            }

            if (info.Balance.HasValue)
            {
                state.Balance = info.Balance.Value;
            }

            if (info.Ttl.HasValue)
            {
                state.RenewsAt = UtcNow.AddSeconds(Math.Max(0, info.Ttl.Value));
            }
        }

        private static bool TryParse<T>(string content, out T result)
            where T : new()
        {
            result = default;
            if (content.IsNullOrWhiteSpace())
            {
                return false;
            }

            try
            {
                result = Json.Deserialize<T>(content);
                return result != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private enum BudgetMode
        {
            Unknown,
            Budget,
            NoBudget
        }

        private class DomainState
        {
            public SemaphoreSlim SyncRoot { get; } = new SemaphoreSlim(1, 1);
            public BudgetMode Mode { get; set; }
            public Dictionary<string, decimal> Catalog { get; set; }
            public DateTime? CatalogExpiresAt { get; set; }
            public decimal? Balance { get; set; }
            public DateTime? RenewsAt { get; set; }
            public Queue<DateTime> FallbackRequests { get; } = new Queue<DateTime>();
        }
    }
}
