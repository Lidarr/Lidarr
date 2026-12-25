using System;

namespace NzbDrone.Core.Parser
{
    public class AcoustIdUserKeyLink
    {
        public string ApiKey { get; set; }
        public string Code { get; set; }
        public string Url { get; set; }
        public DateTime Expires { get; set; }
    }

    public class AcoustIdUserKeyLinkStatus
    {
        // pending, approved, declined, expired, revoked or unknown
        public string State { get; set; }
        public DateTime? Expires { get; set; }

        // Set once the link is approved
        public string ApiKey { get; set; }
    }
}
