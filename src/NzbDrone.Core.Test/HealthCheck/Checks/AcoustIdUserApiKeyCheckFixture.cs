using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.HealthCheck.Checks;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.HealthCheck.Checks
{
    [TestFixture]
    public class AcoustIdUserApiKeyCheckFixture : CoreTest<AcoustIdUserApiKeyCheck>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString(It.IsAny<string>()))
                  .Returns("No AcoustID user API key has been added");

            GivenFingerprinting(AllowFingerprinting.NewFiles);
        }

        private void GivenFingerprinting(AllowFingerprinting allowFingerprinting)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowFingerprinting)
                  .Returns(allowFingerprinting);
        }

        private void GivenUserApiKey(string userApiKey)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AcoustIdUserApiKey)
                  .Returns(userApiKey);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void should_return_warning_if_user_api_key_not_set(string userApiKey)
        {
            GivenUserApiKey(userApiKey);

            Subject.Check().ShouldBeWarning("No AcoustID user API key has been added", "https://acoustid.org/api-key");
        }

        [TestCase(AllowFingerprinting.NewFiles)]
        [TestCase(AllowFingerprinting.AllFiles)]
        public void should_return_ok_if_user_api_key_set(AllowFingerprinting allowFingerprinting)
        {
            GivenFingerprinting(allowFingerprinting);
            GivenUserApiKey("userKey");

            Subject.Check().ShouldBeOk();
        }

        [Test]
        public void should_return_warning_if_user_api_key_rejected()
        {
            GivenUserApiKey("userKey");

            Mocker.GetMock<IFingerprintingService>()
                  .Setup(s => s.IsUserApiKeyRejected())
                  .Returns(true);

            Subject.Check().ShouldBeWarning(wikiFragment: "https://acoustid.org/api-key");
        }

        [Test]
        public void should_return_ok_if_fingerprinting_disabled()
        {
            GivenFingerprinting(AllowFingerprinting.Never);
            GivenUserApiKey(null);

            Subject.Check().ShouldBeOk();
        }
    }
}
