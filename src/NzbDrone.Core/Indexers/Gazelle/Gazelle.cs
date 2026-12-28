using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.ThingiProvider;

namespace NzbDrone.Core.Indexers.Gazelle
{
    public class Gazelle : HttpIndexerBase<GazelleSettings>
    {
        public override string Name => "Gazelle API";
        public override string Protocol => nameof(TorrentDownloadProtocol);
        public override bool SupportsRss => true;
        public override bool SupportsSearch => true;
        public override int PageSize => 50;
        public override TimeSpan RateLimit => TimeSpan.FromSeconds(3);

        private readonly ICached<Dictionary<string, string>> _authCookieCache;
        private readonly IGazelleBudgetService _budgetService;

        public Gazelle(IHttpClient httpClient,
                       ICacheManager cacheManager,
                       IIndexerStatusService indexerStatusService,
                       IConfigService configService,
                       IParsingService parsingService,
                       IGazelleBudgetService budgetService,
                       Logger logger)
            : base(httpClient, indexerStatusService, configService, parsingService, logger)
        {
            _authCookieCache = cacheManager.GetCache<Dictionary<string, string>>(GetType(), "authCookies");
            _budgetService = budgetService;
        }

        public override IIndexerRequestGenerator GetRequestGenerator()
        {
            return new GazelleRequestGenerator
            {
                Settings = Settings,
                HttpClient = _httpClient,
                Logger = _logger,
                AuthCookieCache = _authCookieCache,
                BudgetService = _budgetService
            };
        }

        public override IParseIndexerResponse GetParser()
        {
            return new GazelleParser(Settings)
            {
                AuthCookieCache = _authCookieCache
            };
        }

        protected override async Task<IndexerResponse> FetchIndexerResponse(IndexerRequest request)
        {
            if (!Settings.UseApiBudgetPacing)
            {
                return await base.FetchIndexerResponse(request);
            }

            _logger.Debug("Downloading Feed " + request.HttpRequest.ToString(false));

            var response = await _budgetService.ExecuteAsync(request.HttpRequest, Settings.BaseUrl, "browse");

            return new IndexerResponse(request, response);
        }

        protected override IList<ReleaseInfo> CleanupReleases(IEnumerable<ReleaseInfo> releases, bool isRecent = false)
        {
            var cleanReleases = base.CleanupReleases(releases, isRecent);

            if (isRecent)
            {
                cleanReleases = cleanReleases.Take(50).ToList();
            }

            return cleanReleases;
        }

        public override IEnumerable<ProviderDefinition> DefaultDefinitions
        {
            get
            {
                yield return GetDefinition("Orpheus Network", GetSettings("https://orpheus.network"));
            }
        }

        private IndexerDefinition GetDefinition(string name, GazelleSettings settings)
        {
            return new IndexerDefinition
            {
                EnableRss = false,
                EnableAutomaticSearch = false,
                EnableInteractiveSearch = false,
                Name = name,
                Implementation = GetType().Name,
                Settings = settings,
                Protocol = nameof(TorrentDownloadProtocol),
                SupportsRss = SupportsRss,
                SupportsSearch = SupportsSearch
            };
        }

        private GazelleSettings GetSettings(string url)
        {
            var settings = new GazelleSettings { BaseUrl = url };

            return settings;
        }

        protected override async Task Test(List<ValidationFailure> failures)
        {
            // Remove previous cookies when testing incase user or pwd change
            _authCookieCache.Remove(Settings.BaseUrl.Trim().TrimEnd('/'));

            await base.Test(failures);
        }
    }
}
