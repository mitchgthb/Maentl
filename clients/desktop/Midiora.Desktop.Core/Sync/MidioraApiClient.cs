using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DTO;
using Enums;

namespace Midiora.Desktop.Core.Sync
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
    public sealed class MidioraApiClient(HttpClient http) : IDisposable
    {
        public const string ClientId = "maentl-desktop";
        public const string DeviceGrantType = "urn:midiora:params:oauth:grant-type:device_credential";

        public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>The connection to the server, with its limits.</summary>
        public static HttpClient CreateHttp() => new(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = false, // never follow a redirect to another host with the token
            UseCookies = false,
        })
        {
            MaxResponseContentBufferSize = 1024 * 1024, // the real answers are a few kilobytes
            Timeout = TimeSpan.FromSeconds(30),
        };

        private string? _token;
        private DateTimeOffset _tokenExpires;

        /// <summary>Plain HTTP only to this machine (development); everything else must be HTTPS.</summary>
        public static Uri ValidateServer(string address)
        {
            if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
                || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
                throw new ArgumentException("Use the https:// address of your Midiora server.");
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
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await ProblemTitleAsync(response, ct) ?? Answered(response));
            var enrolled = await ReadAsync<DeviceEnrolResponse>(response, ct);
            return IsToken(enrolled.DeviceSecret) && enrolled.TenantId != Guid.Empty && enrolled.DeviceId != Guid.Empty
                ? enrolled with { UserEmail = Shown(enrolled.UserEmail) } : throw NotMidiora();
        }

        public async Task<DeviceSessionResponse> GetSessionAsync(DeviceCredential device, CancellationToken ct)
        {
            using var response = await SendAuthorizedAsync(device, () => new HttpRequestMessage(HttpMethod.Get, new Uri(device.Server, "api/ingest/session")), ct);
            await EnsureAsync(device, response, ct);
            var session = await ReadAsync<DeviceSessionResponse>(response, ct);
            return session.DeviceId != Guid.Empty ? session : throw NotMidiora();
        }

        public async Task<ActivityBatchResult> SendAsync(DeviceCredential device, IReadOnlyList<ActivityRequest> activities, CancellationToken ct)
        {
            using var response = await SendAuthorizedAsync(device, () => new HttpRequestMessage(HttpMethod.Post, new Uri(device.Server, "api/ingest/activities"))
            {
                Content = JsonContent.Create(new ActivityBatchRequest { Activities = activities.ToList() }, options: Json),
            }, ct);
            await EnsureAsync(device, response, ct);
            // Midiora says of each block what it did with it. Without that nothing is known to have arrived.
            var result = await ReadAsync<ActivityBatchResult>(response, ct);
            return result.Accepted + result.Duplicates + result.Expired + result.Paused + result.Excluded > 0 ? result : throw NotMidiora();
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
                if (title is not null) throw new BatchRejectedException(response.StatusCode, title);
            }
            // Refused blocks are thrown away, so only for what Midiora itself says about their content. Any other
            // answer (a hotel network, a proxy, a wrong address, a server being updated) leaves them waiting.
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge
                || response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity && title is not null)
                throw new BatchRejectedException(response.StatusCode, title ?? Answered(response));
            throw new HttpRequestException(title ?? Answered(response), null, response.StatusCode);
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

            var body = await ReadObjectAsync(response, ct);
            if (!response.IsSuccessStatusCode)
            {
                _token = null;
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized && Text(body, "error") == "invalid_grant")
                    throw new DeviceRevokedException(Text(body, "error_description") is { } reason ? Shown(reason) : "Device revoked.");
                throw new HttpRequestException($"Token request failed ({(int)response.StatusCode}).", null, response.StatusCode);
            }

            _token = Text(body, "access_token") is { } token && IsToken(token) ? token : throw NotMidiora();
            var lifetime = body!.Value.TryGetProperty("expires_in", out var expires) && expires.ValueKind == JsonValueKind.Number && expires.TryGetInt32(out var seconds)
                ? Math.Min(seconds, 3600) : 300;
            _tokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, lifetime - 60)); // renew a minute early
            return _token;
        }

        // ----- answers: whoever gives them, only what is expected gets further than here -----

        private static HttpRequestException NotMidiora() => new("The answer did not come from Midiora.");

        private static string Answered(HttpResponseMessage response) => Texts.Tr("The server answered {0}.", (int)response.StatusCode);

        private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) where T : class
        {
            try { return await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw NotMidiora(); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { throw NotMidiora(); }
        }

        private static async Task<JsonElement?> ReadObjectAsync(HttpResponseMessage response, CancellationToken ct)
        {
            try { return await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct) is { ValueKind: JsonValueKind.Object } body ? body : null; }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return null; }
        }

        private static string? Text(JsonElement? body, string name) =>
            body is { } b && b.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        /// <summary>The reason Midiora gives, or null when it is no such answer.</summary>
        private static async Task<string?> ProblemTitleAsync(HttpResponseMessage response, CancellationToken ct) =>
            Text(await ReadObjectAsync(response, ct), "title") is { Length: > 0 } title ? Shown(title) : null;

        /// <summary>Something that can go in a header: no spaces, line breaks or anything outside ASCII.</summary>
        private static bool IsToken(string? text) => text is { Length: > 0 and <= 16 * 1024 } && text.All(c => c is > ' ' and < (char)0x7F);

        /// <summary>Text of the server as it is shown to the user: short, on one line.</summary>
        private static string Shown(string? text) => Capture.Redactor.OneLine(text ?? "", 200);

        public void Dispose() => http.Dispose();
    }
}
