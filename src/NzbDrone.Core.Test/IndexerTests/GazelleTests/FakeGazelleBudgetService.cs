using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Indexers.Gazelle;

namespace NzbDrone.Core.Test.IndexerTests.GazelleTests
{
    public class FakeGazelleBudgetService : GazelleBudgetService
    {
        public FakeGazelleBudgetService(IHttpClient httpClient, Logger logger)
            : base(httpClient, logger)
        {
        }

        public DateTime Now { get; set; } = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public List<TimeSpan> Delays { get; } = new List<TimeSpan>();

        protected override DateTime UtcNow => Now;

        protected override Task DelayAsync(TimeSpan delay)
        {
            Delays.Add(delay);
            Now = Now.Add(delay);
            return Task.CompletedTask;
        }
    }
}
