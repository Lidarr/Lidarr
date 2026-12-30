using System.Collections.Generic;
using FluentValidation;
using FluentValidation.Results;
using Lidarr.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Parser;

namespace Lidarr.Api.V1.AcoustId
{
    [V1ApiController("acoustid")]
    public class AcoustIdController : Controller
    {
        private const string FieldName = "acoustIdConnect";

        private readonly IFingerprintingService _fingerprintingService;
        private readonly ILocalizationService _localizationService;

        public AcoustIdController(IFingerprintingService fingerprintingService, ILocalizationService localizationService)
        {
            _fingerprintingService = fingerprintingService;
            _localizationService = localizationService;
        }

        [HttpPost("action/{name}")]
        [Produces("application/json")]
        public IActionResult RequestAction(string name, [FromQuery] string callbackUrl)
        {
            var data = name switch
            {
                "startOAuth" => StartOAuth(callbackUrl),
                "getOAuthToken" => GetOAuthToken(),
                _ => new { }
            };

            // Serialized the same way as the provider actions
            return Content(data.ToJson(), "application/json");
        }

        private object StartOAuth(string callbackUrl)
        {
            var link = _fingerprintingService.RequestUserKeyLink(callbackUrl);

            if (link == null)
            {
                throw Failure("AcoustIdConnectFailed");
            }

            return new
            {
                OauthUrl = link.Url
            };
        }

        private object GetOAuthToken()
        {
            var status = _fingerprintingService.CompleteUserKeyLink();

            if (status == null)
            {
                throw Failure("AcoustIdConnectFailed");
            }

            if (status.State == "pending")
            {
                throw Failure("AcoustIdConnectNotApproved");
            }

            if (status.State != "approved")
            {
                throw Failure("AcoustIdConnectEnded");
            }

            return new
            {
                AcoustIdUserApiKey = status.ApiKey
            };
        }

        private ValidationException Failure(string messageKey)
        {
            return new ValidationException(new List<ValidationFailure>
            {
                new ValidationFailure(FieldName, _localizationService.GetLocalizedString(messageKey))
            });
        }
    }
}
