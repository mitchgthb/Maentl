using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Maentl.Tests.Integration;

/// <summary>
/// Stands in for login.microsoftonline.com behind the real library (MSAL) and our own HTTP client, so
/// the tests see exactly what Midiora sends. Only the token endpoint exists here.
/// </summary>
public sealed class FakeMicrosoft : HttpMessageHandler
{
    public const string DefaultScope = "openid profile email https://graph.microsoft.com/Calendars.ReadBasic https://graph.microsoft.com/Mail.ReadBasic";

    public sealed record Person(Guid Directory, Guid Id, string Name);

    /// <summary>Who signs in with which code.</summary>
    public Dictionary<string, Person> Codes { get; } = [];

    public string Scope { get; set; } = DefaultScope;

    /// <summary>For instance invalid_grant: what every request gets instead of tokens.</summary>
    public string? Error { get; set; }

    public bool Down { get; set; }

    public List<(Uri Url, Dictionary<string, string> Form)> Requests { get; } = [];

    /// <summary>Runs while Microsoft "thinks": what happens in the firm in the meantime.</summary>
    public Func<Task>? Meanwhile { get; set; }

    private readonly Dictionary<string, Person> _refresh = [];

    private static string Part(object o) => WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(o));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("No connection.");
        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct)).ToDictionary(p => p.Key, p => p.Value.ToString());
        lock (Requests) Requests.Add((request.RequestUri!, form));
        if (Meanwhile is { } meanwhile) await meanwhile();

        var person = form["grant_type"] == "authorization_code" ? Codes.GetValueOrDefault(form["code"]) : _refresh.GetValueOrDefault(form["refresh_token"]);
        if (Error is not null || person is null)
            return Json(HttpStatusCode.BadRequest, new { error = Error ?? "invalid_grant", error_description = "AADSTS70000: secret-detail", correlation_id = Guid.NewGuid() });

        var refresh = "refresh-" + Guid.NewGuid().ToString("N");
        _refresh[refresh] = person;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Json(HttpStatusCode.OK, new
        {
            token_type = "Bearer", scope = Scope, expires_in = 3600, ext_expires_in = 3600,
            access_token = "access-" + Guid.NewGuid().ToString("N"),
            refresh_token = refresh,
            id_token = $"{Part(new { alg = "none" })}.{Part(new
            {
                aud = form["client_id"], iss = $"https://login.microsoftonline.com/{person.Directory}/v2.0", iat = now, nbf = now, exp = now + 3600,
                oid = person.Id, tid = person.Directory, sub = "sub-" + person.Id, preferred_username = person.Name, name = person.Name, ver = "2.0",
            })}.",
            client_info = Part(new { uid = person.Id, utid = person.Directory }),
        });
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
