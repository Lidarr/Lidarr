using FluentValidation;
using Lidarr.Http;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace Lidarr.Api.V1.Config
{
    [V1ApiController("config/mediamanagement")]
    public class MediaManagementConfigController : ConfigController<MediaManagementConfigResource>
    {
        private readonly IFingerprintingService _fingerprintingService;
        private readonly ILocalizationService _localizationService;

        public MediaManagementConfigController(IConfigService configService,
                                           IFingerprintingService fingerprintingService,
                                           ILocalizationService localizationService,
                                           PathExistsValidator pathExistsValidator,
                                           FolderChmodValidator folderChmodValidator,
                                           FolderWritableValidator folderWritableValidator,
                                           ArtistPathValidator artistPathValidator,
                                           StartupFolderValidator startupFolderValidator,
                                           SystemFolderValidator systemFolderValidator,
                                           RootFolderAncestorValidator rootFolderAncestorValidator,
                                           RootFolderValidator rootFolderValidator)
            : base(configService)
        {
            _fingerprintingService = fingerprintingService;
            _localizationService = localizationService;

            SharedValidator.RuleFor(c => c.RecycleBin).IsValidPath()
                                                      .SetValidator(folderWritableValidator)
                                                      .SetValidator(rootFolderValidator)
                                                      .SetValidator(pathExistsValidator)
                                                      .SetValidator(artistPathValidator)
                                                      .SetValidator(rootFolderAncestorValidator)
                                                      .SetValidator(startupFolderValidator)
                                                      .SetValidator(systemFolderValidator)
                                                      .When(c => !string.IsNullOrWhiteSpace(c.RecycleBin));
            SharedValidator.RuleFor(c => c.RecycleBinCleanupDays).GreaterThanOrEqualTo(0);
            SharedValidator.RuleFor(c => c.ChmodFolder).SetValidator(folderChmodValidator).When(c => !string.IsNullOrEmpty(c.ChmodFolder) && (OsInfo.IsLinux || OsInfo.IsOsx));
            SharedValidator.RuleFor(c => c.ScriptImportPath).IsValidPath().When(c => c.UseScriptImport);
            SharedValidator.RuleFor(c => c.MinimumFreeSpaceWhenImporting).GreaterThanOrEqualTo(100);

            // Only check the key with AcoustID when it's changed, or re-saved after being rejected so saving works as a retry.
            // Keys that can't be checked right now are allowed.
            SharedValidator.RuleFor(c => c.AcoustIdUserApiKey)
                           .Must(k => _fingerprintingService.ValidateUserApiKey(k) != false)
                           .When(c => c.AllowFingerprinting != AllowFingerprinting.Never &&
                                      c.AcoustIdUserApiKey.IsNotNullOrWhiteSpace() &&
                                      (c.AcoustIdUserApiKey.Trim() != _configService.AcoustIdUserApiKey?.Trim() || _fingerprintingService.IsUserApiKeyRejected()))
                           .WithMessage(_ => _localizationService.GetLocalizedString("AcoustIdUserApiKeyInvalid"));
        }

        protected override MediaManagementConfigResource ToResource(IConfigService model)
        {
            return MediaManagementConfigResourceMapper.ToResource(model);
        }
    }
}
