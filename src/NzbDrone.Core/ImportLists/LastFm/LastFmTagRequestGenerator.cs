using System.Collections.Generic;
using NzbDrone.Common.Http;

namespace NzbDrone.Core.ImportLists.LastFm
{
    public class LastFmTagRequestGenerator : IImportListRequestGenerator
    {
        public LastFmTagSettings Settings { get; set; }

        public int MaxPages { get; set; }
        public int PageSize { get; set; }

        public LastFmTagRequestGenerator()
        {
            MaxPages = 1;
            PageSize = 1000;
        }

        public virtual ImportListPageableRequestChain GetListItems()
        {
            var pageableRequests = new ImportListPageableRequestChain();

            pageableRequests.Add(GetPagedRequests());

            return pageableRequests;
        }

        private IEnumerable<ImportListRequest> GetPagedRequests()
        {
            var request = new HttpRequestBuilder(Settings.BaseUrl)
                .AddQueryParam("api_key", Settings.ApiKey)
                .AddQueryParam("method", "tag.gettopartists")
                .AddQueryParam("tag", Settings.TagId)
                .AddQueryParam("limit", Settings.Count)
                .AddQueryParam("format", "json")
                .Accept(HttpAccept.Json)
                .Build();
            request.SuppressHttpError = true;

            yield return new ImportListRequest(request);
        }
    }
}
