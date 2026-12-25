using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.HealthCheck.Checks
{
    [CheckOn(typeof(ConfigSavedEvent))]
    [CheckOn(typeof(AcoustIdUserApiKeyRejectedEvent))]
    public class AcoustIdUserApiKeyCheck : HealthCheckBase
    {
        private readonly IConfigService _configService;
        private readonly IFingerprintingService _fingerprintingService;

        public AcoustIdUserApiKeyCheck(IConfigService configService,
                                       IFingerprintingService fingerprintingService,
                                       ILocalizationService localizationService)
            : base(localizationService)
        {
            _configService = configService;
            _fingerprintingService = fingerprintingService;
        }

        public override HealthCheck Check()
        {
            // Lookups aren't made when fingerprinting is disabled, so no key is needed
            if (_configService.AllowFingerprinting == AllowFingerprinting.Never)
            {
                return new HealthCheck(GetType());
            }

            if (_configService.AcoustIdUserApiKey.IsNullOrWhiteSpace())
            {
                return new HealthCheck(GetType(),
                    HealthCheckResult.Warning,
                    HealthCheckReason.AcoustIdUserApiKeyMissing,
                    _localizationService.GetLocalizedString("AcoustIdUserApiKeyCheckMessage"),
                    "https://acoustid.org/api-key");
            }

            if (_fingerprintingService.IsUserApiKeyRejected())
            {
                return new HealthCheck(GetType(),
                    HealthCheckResult.Warning,
                    HealthCheckReason.AcoustIdUserApiKeyRejected,
                    _localizationService.GetLocalizedString("AcoustIdUserApiKeyRejectedCheckMessage"),
                    "https://acoustid.org/api-key");
            }

            return new HealthCheck(GetType());
        }
    }
}
