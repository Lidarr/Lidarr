using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Parser
{
    public interface IFingerprintingService
    {
        bool IsSetup();
        Version FpcalcVersion();
        bool IsUserApiKeyRejected();
        bool? ValidateUserApiKey(string userApiKey);
        AcoustIdUserKeyLink RequestUserKeyLink(string returnUrl);
        AcoustIdUserKeyLinkStatus GetUserKeyLinkStatus(string userApiKey);
        AcoustIdUserKeyLinkStatus CompleteUserKeyLink();
        void Lookup(List<LocalTrack> tracks, double threshold);
    }

    public class AcoustId
    {
        public double Duration { get; set; }
        public string Fingerprint { get; set; }
    }

    public class FingerprintingService : IFingerprintingService
    {
        private const string MissingUserApiKeyMessage = "AcoustID API key not set. Skipping fingerprinting";
        private const string RejectedUserApiKeyMessage = "AcoustID rejected the user API key. Fingerprinting is disabled.";

        private const string _acoustIdUrl = "https://api.acoustid.org/v2/lookup";
        private const string _acoustIdRequestLinkUrl = "https://api.acoustid.org/v2/user/request_link";
        private const string _acoustIdLinkStatusUrl = "https://api.acoustid.org/v2/user/link_status";
        private const string _acoustIdApiKey = "QANd68ji1L";

        // Any AcoustID track id works to check a user API key, this is the example from the AcoustID API documentation
        private const string _acoustIdValidationTrackId = "9ff43b6a-4f16-427c-93c2-92307ca505e0";
        private const int _fingerprintingTimeout = 10000;
        private const string MissingUserApiKeyCacheKey = "missing";
        private const string PendingUserKeyLinkCacheKey = "pending";
        private static readonly TimeSpan UserApiKeyWarningInterval = TimeSpan.FromHours(1);

        private readonly Logger _logger;
        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IHttpRequestBuilderFactory _customerRequestBuilder;
        private readonly ICached<AcoustId> _cache;
        private readonly ICached<bool> _rejectedUserApiKeys;
        private readonly ICached<bool> _userApiKeyWarnings;
        private readonly ICached<AcoustIdUserKeyLink> _userKeyLinks;

        private readonly string _fpcalcPath;
        private readonly Version _fpcalcVersion;
        private readonly string _fpcalcArgs;

        public FingerprintingService(Logger logger,
                                     IHttpClient httpClient,
                                     IConfigService configService,
                                     IEventAggregator eventAggregator,
                                     ICacheManager cacheManager)
        {
            _logger = logger;
            _httpClient = httpClient;
            _configService = configService;
            _eventAggregator = eventAggregator;
            _cache = cacheManager.GetCache<AcoustId>(GetType());
            _rejectedUserApiKeys = cacheManager.GetCache<bool>(GetType(), "rejectedUserApiKeys");
            _userApiKeyWarnings = cacheManager.GetCache<bool>(GetType(), "userApiKeyWarnings");
            _userKeyLinks = cacheManager.GetCache<AcoustIdUserKeyLink>(GetType(), "userKeyLinks");

            _customerRequestBuilder = new HttpRequestBuilder(_acoustIdUrl).CreateFactory();

            // An exception here will cause Lidarr to fail to start, so catch any errors
            try
            {
                _fpcalcPath = GetFpcalcPath();

                if (_fpcalcPath.IsNotNullOrWhiteSpace())
                {
                    _fpcalcVersion = GetFpcalcVersion();
                    _fpcalcArgs = GetFpcalcArgs();
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Something went wrong detecting fpcalc");
            }
        }

        public bool IsSetup() => _fpcalcPath.IsNotNullOrWhiteSpace();
        public Version FpcalcVersion() => _fpcalcVersion;

        public bool IsUserApiKeyRejected()
        {
            var userApiKey = _configService.AcoustIdUserApiKey?.Trim();

            return userApiKey.IsNotNullOrWhiteSpace() && _rejectedUserApiKeys.Find(userApiKey);
        }

        private string GetFpcalcPath()
        {
            string path = null;

            // Take the fpcalc from the install directory if it exists
            path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fpcalc");
            if (OsInfo.IsWindows)
            {
                path += ".exe";
            }

            if (File.Exists(path))
            {
                return path;
            }

            // Otherwise search path for a candidate and check it works
            if (OsInfo.IsLinux)
            {
                // must be on users path on Linux
                path = "fpcalc";

                // check that the command exists
                var p = new Process();
                p.StartInfo.FileName = path;
                p.StartInfo.Arguments = "-version";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.CreateNoWindow = true;
                p.StartInfo.RedirectStandardOutput = true;

                try
                {
                    p.Start();

                    // To avoid deadlocks, always read the output stream first and then wait.
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(1000);
                }
                catch
                {
                    _logger.Debug("fpcalc not found");
                    return null;
                }

                return path;
            }
            else
            {
                // on OSX / Windows, we have put fpcalc in the application folder
                _logger.Warn("fpcalc missing from application directory");
                return null;
            }
        }

        private Version GetFpcalcVersion()
        {
            if (_fpcalcPath == null)
            {
                return null;
            }

            var p = new Process();
            p.StartInfo.FileName = _fpcalcPath;
            p.StartInfo.Arguments = $"-version";
            p.StartInfo.UseShellExecute = false;
            p.StartInfo.CreateNoWindow = true;
            p.StartInfo.RedirectStandardOutput = true;

            p.Start();

            // To avoid deadlocks, always read the output stream first and then wait.
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1000);

            if (p.ExitCode != 0)
            {
                _logger.Warn("Could not get fpcalc version (may be known issue with fpcalc v1.4)");
                return null;
            }

            var versionstring = Regex.Match(output, @"\d\.\d\.\d").Value;
            if (versionstring.IsNullOrWhiteSpace())
            {
                return null;
            }

            var version = new Version(versionstring);
            _logger.Debug($"fpcalc version: {version}");

            return version;
        }

        private string GetFpcalcArgs()
        {
            var args = "";

            if (_fpcalcVersion == null)
            {
                return args;
            }

            if (_fpcalcVersion >= new Version("1.4.0"))
            {
                args = "-json";
            }

            if (_fpcalcVersion >= new Version("1.4.3"))
            {
                args += " -ignore-errors";
            }

            return args;
        }

        public AcoustId ParseFpcalcJsonOutput(string output)
        {
            return Json.Deserialize<AcoustId>(output);
        }

        public AcoustId ParseFpcalcTextOutput(string output)
        {
            var durationstring = Regex.Match(output, @"(?<=DURATION=)[\d\.]+(?=\s)").Value;
            if (durationstring.IsNullOrWhiteSpace() || !double.TryParse(durationstring, out var duration))
            {
                return null;
            }

            var fingerprint = Regex.Match(output, @"(?<=FINGERPRINT=)[^\s]+").Value;
            if (fingerprint.IsNullOrWhiteSpace())
            {
                return null;
            }

            return new AcoustId
            {
                Duration = duration,
                Fingerprint = fingerprint
            };
        }

        public AcoustId ParseFpcalcOutput(string output)
        {
            if (output.IsNullOrWhiteSpace())
            {
                return null;
            }

            if (_fpcalcArgs.Contains("-json"))
            {
                return ParseFpcalcJsonOutput(output);
            }
            else
            {
                return ParseFpcalcTextOutput(output);
            }
        }

        public AcoustId GetFingerprint(string file)
        {
            return _cache.Get(file, () => GetFingerprintUncached(file), TimeSpan.FromMinutes(30));
        }

        private AcoustId GetFingerprintUncached(string file)
        {
            if (IsSetup() && File.Exists(file))
            {
                var p = new Process();
                p.StartInfo.FileName = _fpcalcPath;
                p.StartInfo.Arguments = $"{_fpcalcArgs} \"{file}\"";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.CreateNoWindow = true;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.RedirectStandardError = true;

                _logger.Trace("Executing {0} {1}", p.StartInfo.FileName, p.StartInfo.Arguments);

                var output = new StringBuilder();
                var error = new StringBuilder();

                // see https://stackoverflow.com/questions/139593/processstartinfo-hanging-on-waitforexit-why?lq=1
                // this is most likely overkill...
                using (var outputWaitHandle = new AutoResetEvent(false))
                {
                    using (var errorWaitHandle = new AutoResetEvent(false))
                    {
                        DataReceivedEventHandler outputHandler = (sender, e) =>
                        {
                            if (e.Data == null)
                            {
                                outputWaitHandle.Set();
                            }
                            else
                            {
                                output.AppendLine(e.Data);
                            }
                        };

                        DataReceivedEventHandler errorHandler =  (sender, e) =>
                        {
                            if (e.Data == null)
                            {
                                errorWaitHandle.Set();
                            }
                            else
                            {
                                error.AppendLine(e.Data);
                            }
                        };

                        p.OutputDataReceived += outputHandler;
                        p.ErrorDataReceived += errorHandler;

                        p.Start();

                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();

                        if (p.WaitForExit(_fingerprintingTimeout) &&
                            outputWaitHandle.WaitOne(_fingerprintingTimeout) &&
                            errorWaitHandle.WaitOne(_fingerprintingTimeout))
                        {
                            // Process completed.
                            if (p.ExitCode != 0)
                            {
                                _logger.Warn($"fpcalc error: {error}");
                                return null;
                            }
                            else
                            {
                                return ParseFpcalcOutput(output.ToString());
                            }
                        }
                        else
                        {
                            // Timed out.  Remove handlers to avoid object disposed error
                            p.OutputDataReceived -= outputHandler;
                            p.ErrorDataReceived -= errorHandler;

                            _logger.Warn($"fpcalc timed out. {error}");
                            return null;
                        }
                    }
                }
            }

            return null;
        }

        // Returns false if AcoustID rejects the key, or null if it couldn't be checked
        public bool? ValidateUserApiKey(string userApiKey)
        {
            userApiKey = userApiKey?.Trim();

            if (userApiKey.IsNullOrWhiteSpace())
            {
                return false;
            }

            var httpRequest = _customerRequestBuilder.Create()
                .WithRateLimit(0.334)
                .Build();

            var content = $"client={_acoustIdApiKey}&user={Uri.EscapeDataString(userApiKey)}&format=json&trackid={_acoustIdValidationTrackId}";

            httpRequest.SetContent(Encoding.UTF8.GetBytes(content));
            httpRequest.Headers.ContentType = "application/x-www-form-urlencoded";
            httpRequest.SuppressHttpError = true;
            httpRequest.RequestTimeout = TimeSpan.FromSeconds(10);

            try
            {
                var httpResponse = _httpClient.Post<LookupResponse>(httpRequest);
                var response = httpResponse.Resource;

                if (response?.Error?.Code == AcoustIdErrorCode.InvalidUserApikey)
                {
                    return false;
                }

                if (httpResponse.HasHttpError || response?.Status != "ok")
                {
                    _logger.Warn("Unable to verify AcoustID user API key: {0}", response?.Error?.Message ?? httpResponse.StatusCode.ToString());
                    return null;
                }

                _rejectedUserApiKeys.Remove(userApiKey);

                return true;
            }
            catch (Exception e)
            {
                _logger.Warn(e, "Unable to verify AcoustID user API key");
                return null;
            }
        }

        public AcoustIdUserKeyLink RequestUserKeyLink(string returnUrl)
        {
            var content = $"client={_acoustIdApiKey}&format=json&device={Uri.EscapeDataString(GetDeviceName())}";

            if (returnUrl.IsNotNullOrWhiteSpace() && returnUrl.Length <= 2000 &&
                (returnUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || returnUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                content += $"&return_url={Uri.EscapeDataString(returnUrl)}";
            }

            var response = PostUserKeyRequest<RequestLinkResponse>(_acoustIdRequestLinkUrl, content, null, r => r.Error);
            var link = response?.User?.Link;

            if (response?.User?.ApiKey.IsNullOrWhiteSpace() != false || link == null)
            {
                _logger.Warn("Unable to request an AcoustID user key link: {0}", response?.Error?.Message ?? "invalid response");
                return null;
            }

            // The key only works once the user approves it, CompleteUserKeyLink returns it then
            var userKeyLink = new AcoustIdUserKeyLink
            {
                ApiKey = response.User.ApiKey,
                Code = link.Code,
                Url = link.Url,
                Expires = link.Expires
            };

            _userKeyLinks.Set(PendingUserKeyLinkCacheKey, userKeyLink, link.Expires.Subtract(DateTime.UtcNow));

            return userKeyLink;
        }

        public AcoustIdUserKeyLinkStatus CompleteUserKeyLink()
        {
            var pending = _userKeyLinks.Find(PendingUserKeyLinkCacheKey);

            if (pending == null)
            {
                return new AcoustIdUserKeyLinkStatus { State = "expired" };
            }

            var status = GetUserKeyLinkStatus(pending.ApiKey);

            if (status == null)
            {
                return null;
            }

            if (status.State == "approved")
            {
                status.ApiKey = pending.ApiKey;
            }

            // Keep a pending link so the user can approve it and try again
            if (status.State != "pending")
            {
                _userKeyLinks.Remove(PendingUserKeyLinkCacheKey);
            }

            return status;
        }

        public AcoustIdUserKeyLinkStatus GetUserKeyLinkStatus(string userApiKey)
        {
            if (userApiKey.IsNullOrWhiteSpace())
            {
                return null;
            }

            var response = PostUserKeyRequest<LinkStatusResponse>(_acoustIdLinkStatusUrl, $"client={_acoustIdApiKey}&format=json", userApiKey.Trim(), r => r.Error);

            if (response?.Key?.State == null)
            {
                _logger.Debug("Unable to get AcoustID user key link status: {0}", response?.Error?.Message ?? "invalid response");
                return null;
            }

            return new AcoustIdUserKeyLinkStatus
            {
                State = response.Key.State,
                Expires = response.Key.Expires
            };
        }

        private T PostUserKeyRequest<T>(string url, string content, string userApiKey, Func<T, LookupError> getError, int retry = 3)
            where T : class, new()
        {
            var httpRequest = new HttpRequestBuilder(url).Build();
            httpRequest.Method = System.Net.Http.HttpMethod.Post;
            httpRequest.SetContent(Encoding.UTF8.GetBytes(content));
            httpRequest.Headers.ContentType = "application/x-www-form-urlencoded";
            httpRequest.SuppressHttpError = true;
            httpRequest.RequestTimeout = TimeSpan.FromSeconds(10);

            // The header keeps the user key out of URLs and logs
            if (userApiKey.IsNotNullOrWhiteSpace())
            {
                httpRequest.Headers.Add("Acoustid-User-Key", userApiKey);
            }

            try
            {
                var response = _httpClient.Post<T>(httpRequest).Resource;

                if (response != null && getError(response)?.Code == AcoustIdErrorCode.TooManyRequests && retry > 0)
                {
                    _logger.Trace("Too many requests, retrying in 1s");
                    Thread.Sleep(TimeSpan.FromSeconds(1));
                    return PostUserKeyRequest(url, content, userApiKey, getError, retry - 1);
                }

                return response;
            }
            catch (Exception e)
            {
                _logger.Warn(e, "AcoustID request failed");
                return null;
            }
        }

        private static string GetDeviceName()
        {
            var name = $"Lidarr on {Environment.MachineName}";

            return name.Length > 100 ? name.Substring(0, 100) : name;
        }

        public void Lookup(List<LocalTrack> tracks, double threshold)
        {
            if (!IsSetup())
            {
                return;
            }

            // Check the key before fingerprinting so no time is spent on files that can't be looked up
            var userApiKey = GetUserApiKey();

            if (userApiKey == null)
            {
                return;
            }

            Lookup(tracks.Select(x => Tuple.Create(x, GetFingerprint(x.Path))).ToList(), threshold, userApiKey);
        }

        public void Lookup(List<Tuple<LocalTrack, AcoustId>> files, double threshold)
        {
            var userApiKey = GetUserApiKey();

            if (userApiKey == null)
            {
                return;
            }

            Lookup(files, threshold, userApiKey);
        }

        private void Lookup(List<Tuple<LocalTrack, AcoustId>> files, double threshold, string userApiKey)
        {
            var toLookup = files.Where(x => x.Item2 != null).ToList();
            if (!toLookup.Any())
            {
                return;
            }

            var request = GenerateRequest(toLookup, userApiKey);
            var response = GetResponse(request, userApiKey);
            ParseResponse(response, toLookup, threshold);
        }

        public HttpRequest GenerateRequest(List<Tuple<LocalTrack, AcoustId>> toLookup, string userApiKey)
        {
            var httpRequest = _customerRequestBuilder.Create()
                .WithRateLimit(0.334)
                .Build();

            var sb = new StringBuilder($"client={_acoustIdApiKey}&user={Uri.EscapeDataString(userApiKey)}&format=json&meta=recordingids&batch=1", 2000);
            for (var i = 0; i < toLookup.Count; i++)
            {
                sb.Append($"&duration.{i}={toLookup[i].Item2.Duration:F0}&fingerprint.{i}={toLookup[i].Item2.Fingerprint}");
            }

            // they prefer a gzipped body
            httpRequest.SetContent(Encoding.UTF8.GetBytes(sb.ToString()).Compress());
            httpRequest.Headers.Add("Content-Encoding", "gzip");
            httpRequest.Headers.ContentType = "application/x-www-form-urlencoded";
            httpRequest.SuppressHttpError = true;
            httpRequest.RequestTimeout = TimeSpan.FromSeconds(5);

            return httpRequest;
        }

        public LookupResponse GetResponse(HttpRequest request, string userApiKey, int retry = 3)
        {
            HttpResponse<LookupResponse> httpResponse;

            try
            {
                httpResponse = _httpClient.Post<LookupResponse>(request);
            }
            catch (UnexpectedHtmlContentException e)
            {
                _logger.Warn(e, "AcoustId API gave invalid response");
                return retry > 0 ? GetResponse(request, userApiKey, retry - 1) : null;
            }
            catch (Exception e)
            {
                _logger.Warn(e, "AcoustId API lookup failed");
                return null;
            }

            var response = httpResponse.Resource;

            if (httpResponse.HasHttpError || (response != null && response.Status != "ok"))
            {
                if (response?.Error != null)
                {
                    if (response.Error.Code == AcoustIdErrorCode.TooManyRequests && retry > 0)
                    {
                        _logger.Trace($"Too many requests, retrying in 1s");
                        Thread.Sleep(TimeSpan.FromSeconds(1));
                        return GetResponse(request, userApiKey, retry - 1);
                    }

                    if (response.Error.Code == AcoustIdErrorCode.InvalidUserApikey)
                    {
                        // Stop making lookups with this key until it's changed
                        _rejectedUserApiKeys.Set(userApiKey, true);
                        _userApiKeyWarnings.Set(userApiKey, true, UserApiKeyWarningInterval);

                        _logger.Warn(RejectedUserApiKeyMessage);

                        // Let the health check show it on System > Status straight away
                        _eventAggregator.PublishEvent(new AcoustIdUserApiKeyRejectedEvent());
                    }

                    _logger.Debug($"Webservice error {response.Error.Code}: {response.Error.Message}");
                }
                else
                {
                    _logger.Warn("HTTP Error - {0}", httpResponse);
                }

                return null;
            }

            return response;
        }

        private string GetUserApiKey()
        {
            var userApiKey = _configService.AcoustIdUserApiKey?.Trim();

            if (userApiKey.IsNotNullOrWhiteSpace())
            {
                if (!_rejectedUserApiKeys.Find(userApiKey))
                {
                    return userApiKey;
                }

                WarnOncePerInterval(userApiKey, RejectedUserApiKeyMessage);

                return null;
            }

            WarnOncePerInterval(MissingUserApiKeyCacheKey, MissingUserApiKeyMessage);

            return null;
        }

        private void WarnOncePerInterval(string cacheKey, string message)
        {
            if (_userApiKeyWarnings.Find(cacheKey))
            {
                return;
            }

            _userApiKeyWarnings.Set(cacheKey, true, UserApiKeyWarningInterval);

            _logger.Warn(message);
        }

        private void ParseResponse(LookupResponse response, List<Tuple<LocalTrack, AcoustId>> toLookup, double threshold)
        {
            if (response == null)
            {
                return;
            }

            // The API will give errors if fingerprint isn't found or is invalid.
            // We don't want to stop the entire import because the fingerprinting failed
            // so just log and return.
            foreach (var fileResponse in response.Fingerprints)
            {
                if (fileResponse.Results.Count == 0)
                {
                    _logger.Debug("No results for given fingerprint.");
                    continue;
                }

                foreach (var result in fileResponse.Results.Where(x => x.Recordings != null))
                {
                    _logger.Trace("Found: {0}, {1}, {2}", result.Id, result.Score, string.Join(", ", result.Recordings.Select(x => x.Id)));
                }

                var ids = fileResponse.Results.Where(x => x.Score > threshold && x.Recordings != null).SelectMany(y => y.Recordings.Select(z => z.Id)).Distinct().ToList();
                _logger.Trace("All recordings: {0}", string.Join("\n", ids));

                toLookup[fileResponse.index].Item1.AcoustIdResults = ids;
            }

            _logger.Debug("Fingerprinting complete.");

            var serializerSettings = Json.GetSerializerSettings();
            serializerSettings.Formatting = Formatting.None;
            var output = new { Fingerprints = toLookup.Select(x => new { Path = x.Item1.Path, AcoustIdResults = x.Item1.AcoustIdResults }) };
            _logger.Debug($"*** FingerprintingService TestCaseGenerator ***\n{JsonConvert.SerializeObject(output, serializerSettings)}");
        }

        public class LookupResponse
        {
            public string Status { get; set; }
            public LookupError Error { get; set; }
            public List<LookupResultListItem> Fingerprints { get; set; }
        }

        public enum AcoustIdErrorCode
        {
            // https://github.com/acoustid/acoustid-server/blob/f671339ad9ab049c4d4361d3eadb6660a8fe4dda/acoustid/api/errors.py#L10
            UnknownFormat = 1,
            MissingParameter = 2,
            InvalidFingerprint = 3,
            InvalidApikey = 4,
            Internal = 5,
            InvalidUserApikey = 6,
            InvalidUuid = 7,
            InvalidDuration = 8,
            InvalidBitrate = 9,
            InvalidForeignid = 10,
            InvalidMaxDurationDiff = 11,
            NotAllowed = 12,
            ServiceUnavailable = 13,
            TooManyRequests = 14,
            InvalidMusicbrainzAccessToken = 15,
            InsecureRequest = 16,
            UnknownApplication = 17,
            FingerprintNotFound = 18
        }

        public class RequestLinkResponse
        {
            public string Status { get; set; }
            public LookupError Error { get; set; }
            public RequestLinkUser User { get; set; }
        }

        public class RequestLinkUser
        {
            [JsonProperty("apikey")]
            public string ApiKey { get; set; }
            public RequestLinkDetails Link { get; set; }
        }

        public class RequestLinkDetails
        {
            public string Code { get; set; }
            public string Url { get; set; }
            public DateTime Expires { get; set; }
        }

        public class LinkStatusResponse
        {
            public string Status { get; set; }
            public LookupError Error { get; set; }
            public LinkStatusKey Key { get; set; }
        }

        public class LinkStatusKey
        {
            public string State { get; set; }
            public DateTime? Expires { get; set; }
        }

        public class LookupError
        {
            public string Message { get; set; }
            public AcoustIdErrorCode Code { get; set; }
        }

        public class LookupResultListItem
        {
            public int index { get; set; }
            public List<LookupResult> Results { get; set; }
        }

        public class LookupResult
        {
            public string Id { get; set; }
            public double Score { get; set; }
            public List<RecordingResult> Recordings { get; set; }
        }

        public class RecordingResult
        {
            public string Id { get; set; }
        }
    }
}
