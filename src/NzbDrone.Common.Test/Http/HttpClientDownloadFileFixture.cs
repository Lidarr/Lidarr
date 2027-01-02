using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Http;
using NzbDrone.Common.Http.Dispatchers;
using NzbDrone.Common.TPL;
using NzbDrone.Test.Common;
using HttpClient = NzbDrone.Common.Http.HttpClient;

namespace NzbDrone.Common.Test.Http
{
    [TestFixture]
    public class HttpClientDownloadFileFixture : TestBase<HttpClient>
    {
        private static readonly byte[] Payload = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();

        [SetUp]
        public void SetUp()
        {
            Mocker.SetConstant<ICacheManager>(Mocker.Resolve<CacheManager>());
            Mocker.SetConstant<IRateLimitService>(Mocker.Resolve<RateLimitService>());
            Mocker.SetConstant<IEnumerable<IHttpRequestInterceptor>>(Array.Empty<IHttpRequestInterceptor>());
        }

        private void GivenDownloadsThatOverlap(int count)
        {
            var started = 0;
            var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Mocker.GetMock<IHttpDispatcher>()
                .Setup(s => s.GetResponseAsync(It.IsAny<HttpRequest>(), It.IsAny<CookieContainer>()))
                .Returns<HttpRequest, CookieContainer>(async (request, _) =>
                {
                    await request.ResponseStream.WriteAsync(Payload);

                    if (Interlocked.Increment(ref started) == count)
                    {
                        allStarted.SetResult();
                    }

                    await allStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

                    return new HttpResponse(request, new HttpHeader(), Array.Empty<byte>());
                });
        }

        [Test]
        public async Task should_download_same_file_concurrently()
        {
            var file = GetTempFilePath();

            GivenDownloadsThatOverlap(2);

            var subject = Subject;

            await Task.WhenAll(
                Task.Run(() => subject.DownloadFileAsync("http://example.invalid/cover.jpg", file)),
                Task.Run(() => subject.DownloadFileAsync("http://example.invalid/cover.jpg", file)));

            File.ReadAllBytes(file).Should().Equal(Payload);
            Directory.GetFiles(TempFolder, "*.part").Should().BeEmpty();
        }
    }
}
