using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DTO;
using Enums;

namespace TaxFlow.Desktop.Core.Sync
{
    /// <summary>What a paired device keeps (encrypted with DPAPI on Windows).</summary>
    public sealed record DeviceCredential(Uri Server, Guid TenantId, Guid DeviceId, string Secret, string UserEmail, string DeviceName);

    /// <summary>The firm revoked this device, or its user was deactivated: it must be paired again.</summary>
    public sealed class DeviceRevokedException(string message) : Exception(message);

    /// <summary>The server refused the content of a batch (validation).</summary>
    public sealed class BatchRejectedException(HttpStatusCode status, string message) : Exception(message)
    {
        public HttpStatusCode Status { get; } = status;
    }

    /// <summary>
    /// The only network code of the tray app. It talks to one server (chosen at pairing), over
    /// HTTPS except for localhost, and holds the access token in memory only.
    /// </summary>
    public sealed class TaxFlowApiClient(HttpClient http) : IDisposable
    {
        public const string ClientId = "maentl-desktop";
        public const string DeviceGrantType = "urn:taxflow:params:oauth:grant-type:device_credential";

        public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        private string? _token;
        private DateTimeOffset _tokenExpires;

        /// <summary>Plain HTTP only to this machine (development); everything else must be HTTPS.</summary>
        public static Uri ValidateServer(string address)
        {
            if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
                || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0)
                throw new ArgumentException("Use the https:// address of your TaxFlow server.");
            return uri;
        }

        public async Task<DeviceEnrolResponse> EnrolAsync(Uri server, string code, string deviceName, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server, "api/devices/enrol"))
            {
                Content = JsonContent.Create(new DeviceEnrolRequest
                {
                    Code = code, Name = deviceName, Kind = DeviceKind.Desktop, Platform = Environment.OSVersion.VersionString,
                }, options: Json),
            };
            request.Headers.Add("X-CSRF", "1"); // anonymous call: the CSRF rule applies
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await ProblemTitleAsync(response, ct));
            return (await response.Content.ReadFromJsonAsync<DeviceEnrolResponse>(Json, ct))!;
        }

        public async Task<DeviceSessionResponse> GetSessionAsync(DeviceCredential device, CancellationToken ct)
        {
            using var response = await SendAuthorizedAsync(device, () => new HttpRequestMessage(HttpMethod.Get, new Uri(device.Server, "api/ingest/session")), ct);
            await EnsureAsync(device, response, ct);
            return (await response.Content.ReadFromJsonAsync<DeviceSessionResponse>(Json, ct))!;
        }

        public async Task<ActivityBatchResult> SendAsync(DeviceCredential device, IReadOnlyList<ActivityRequest> activities, CancellationToken ct)
        {
            using var response = await SendAuthorizedAsync(device, () => new HttpRequestMessage(HttpMethod.Post, new Uri(device.Server, "api/ingest/activities"))
            {
                Content = JsonContent.Create(new ActivityBatchRequest { Activities = activities.ToList() }, options: Json),
            }, ct);
            await EnsureAsync(device, response, ct);
            return (await response.Content.ReadFromJsonAsync<ActivityBatchResult>(Json, ct))!;
        }

        // One retry with a fresh token when the server says the token expired.
        private async Task<HttpResponseMessage> SendAuthorizedAsync(DeviceCredential device, Func<HttpRequestMessage> create, CancellationToken ct)
        {
            for (var attempt = 0; ; attempt++)
            {
                using var request = create();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(device, forceNew: attempt > 0, ct));
                var response = await http.SendAsync(request, ct);
                if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) return response;
                response.Dispose();
            }
        }

        private async Task EnsureAsync(DeviceCredential device, HttpResponseMessage response, CancellationToken ct)
        {
            if (response.IsSuccessStatusCode) return;
            var title = await ProblemTitleAsync(response, ct);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                // Revoked, or content this device may not send: a new token request tells which
                // (it throws DeviceRevokedException when the device is revoked).
                _token = null;
                await TokenAsync(device, forceNew: true, ct);
                throw new BatchRejectedException(response.StatusCode, title);
            }
            if ((int)response.StatusCode is >= 400 and < 500 and not 408 and not 429)
                throw new BatchRejectedException(response.StatusCode, title);
            throw new HttpRequestException(title, null, response.StatusCode);
        }

        private async Task<string> TokenAsync(DeviceCredential device, bool forceNew, CancellationToken ct)
        {
            if (!forceNew && _token is not null && DateTimeOffset.UtcNow < _tokenExpires) return _token;

            using var response = await http.PostAsync(new Uri(device.Server, "connect/token"), new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = DeviceGrantType,
                ["client_id"] = ClientId,
                ["tenant_id"] = device.TenantId.ToString(),
                ["device_id"] = device.DeviceId.ToString(),
                ["device_secret"] = device.Secret,
            }), ct);

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            if (!response.IsSuccessStatusCode)
            {
                _token = null;
                if (body.TryGetProperty("error", out var error) && error.GetString() == "invalid_grant")
                    throw new DeviceRevokedException(body.TryGetProperty("error_description", out var d) ? d.GetString() ?? "Device revoked." : "Device revoked.");
                throw new HttpRequestException($"Token request failed ({(int)response.StatusCode}).", null, response.StatusCode);
            }

            _token = body.GetProperty("access_token").GetString();
            var lifetime = body.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 300;
            _tokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, lifetime - 60)); // renew a minute early
            return _token!;
        }

        private static async Task<string> ProblemTitleAsync(HttpResponseMessage response, CancellationToken ct)
        {
            try
            {
                var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
                if (body.TryGetProperty("title", out var title) && title.GetString() is { } t) return t;
            }
            catch (JsonException) { }
            catch (NotSupportedException) { }
            return $"The server answered {(int)response.StatusCode}.";
        }

        public void Dispose() => http.Dispose();
    }
}
