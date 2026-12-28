using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Maentl.Tests.Integration;

/// <summary>
/// Stands in for login.microsoftonline.com behind the real library (MSAL) and our own HTTP client, so
/// the tests see exactly what Midiora sends. The token endpoint, the calendar view and the sent items exist here.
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

    /// <summary>One appointment, organised by the owner of the calendar unless said otherwise.</summary>
    public sealed class Event
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Subject { get; set; } = "";
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public string[] Others { get; set; } = [];
        public bool Organizer { get; set; } = true;
        public string Response { get; set; } = "organizer";
        public string Sensitivity { get; set; } = "normal";
        public string ShowAs { get; set; } = "busy";
        public bool Cancelled { get; set; }
        public bool AllDay { get; set; }
    }

    /// <summary>What is in the calendar. The filter in the request is ignored: Midiora must not depend on it.</summary>
    public List<Event> Calendar { get; } = [];

    /// <summary>One message in the sent items.</summary>
    public sealed class Message
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Subject { get; set; } = "";
        public DateTime Created { get; set; }
        public DateTime Sent { get; set; }
        public string[] To { get; set; } = [];
        public string[] Bcc { get; set; } = [];
        public string? Type { get; set; }
    }

    public List<Message> Sent { get; } = [];
    public List<Uri> MailReads { get; } = [];
    public HttpStatusCode MailStatus { get; set; } = HttpStatusCode.OK;

    private HttpResponseMessage SentItems(HttpRequestMessage request)
    {
        lock (MailReads) MailReads.Add(request.RequestUri!);
        if (GraphStatus != HttpStatusCode.OK || MailStatus != HttpStatusCode.OK)
            return Json(GraphStatus != HttpStatusCode.OK ? GraphStatus : MailStatus, new { error = new { code = "secret-detail" } });
        if (Garbled) return Json(HttpStatusCode.OK, new { value = new[] { new { id = "1", subject = "half" } } });

        var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
        int top = int.Parse(query["$top"]!), skip = int.Parse(query["$skip"]!);
        static object[] People(string[] to) => to.Select(a => (object)new { emailAddress = new { name = "Someone", address = a } }).ToArray();
        var answer = new Dictionary<string, object>
        {
            // The period in the filter is ignored: Midiora must not depend on it.
            ["value"] = Sent.OrderBy(m => m.Sent).Skip(skip).Take(top).Select(m =>
            {
                var e = new Dictionary<string, object>
                {
                    ["id"] = m.Id, ["subject"] = m.Subject, ["createdDateTime"] = m.Created.ToString("yyyy-MM-ddTHH:mm:ssZ"), ["sentDateTime"] = m.Sent.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    ["toRecipients"] = People(m.To), ["ccRecipients"] = People([]), ["bccRecipients"] = People(m.Bcc),
                };
                if (m.Type is not null) e["@odata.type"] = m.Type;
                return e;
            }).ToList(),
        };
        if (skip + top < Sent.Count) answer["@odata.nextLink"] = "https://evil.example/next";
        return Json(HttpStatusCode.OK, answer);
    }

    public List<(Uri Url, string Authorization)> Reads { get; } = [];
    public HttpStatusCode GraphStatus { get; set; } = HttpStatusCode.OK;
    public bool Garbled { get; set; }
    public Func<Task>? WhileReading { get; set; }

    private readonly Dictionary<string, Person> _refresh = [];

    private async Task<HttpResponseMessage> CalendarViewAsync(HttpRequestMessage request)
    {
        lock (Reads) Reads.Add((request.RequestUri!, request.Headers.Authorization!.ToString()));
        if (WhileReading is { } meanwhile) await meanwhile();
        if (GraphStatus != HttpStatusCode.OK) return Json(GraphStatus, new { error = new { code = "secret-detail" } });
        if (Garbled) return Json(HttpStatusCode.OK, new { value = new[] { new { id = "1", subject = "half" } } });

        var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
        int top = int.Parse(query["$top"]!), skip = int.Parse(query["$skip"]!);
        DateTime from = DateTime.Parse(query["startDateTime"]!).ToUniversalTime(), to = DateTime.Parse(query["endDateTime"]!).ToUniversalTime();
        var found = Calendar.Where(e => e.End > from && e.Start < to).OrderBy(e => e.Start).ToList();
        static object Time(DateTime t) => new { dateTime = t.ToString("yyyy-MM-ddTHH:mm:ss.fffffff"), timeZone = "UTC" };
        static object Mail(string address) => new { name = address, address };
        var answer = new Dictionary<string, object>
        {
            ["value"] = found.Skip(skip).Take(top).Select(e => new
            {
                id = e.Id, subject = e.Subject, start = Time(e.Start), end = Time(e.End), isAllDay = e.AllDay, isCancelled = e.Cancelled,
                isOrganizer = e.Organizer, sensitivity = e.Sensitivity, showAs = e.ShowAs, responseStatus = new { response = e.Response },
                attendees = e.Others.Select(o => new { type = "required", emailAddress = Mail(o) }).Append(new { type = "resource", emailAddress = Mail("room@jansen.test") }),
                organizer = new { emailAddress = Mail(e.Organizer ? "me@firm-a.example" : e.Others[0]) },
            }).ToList(),
        };
        if (skip + top < found.Count) answer["@odata.nextLink"] = "https://evil.example/next";
        return Json(HttpStatusCode.OK, answer);
    }

    private static string Part(object o) => WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(o));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("No connection.");
        if (request.RequestUri is { Host: "graph.microsoft.com", AbsolutePath: "/v1.0/me/mailFolders/sentitems/messages" } && request.Method == HttpMethod.Get) return SentItems(request);
        if (request.RequestUri is { Host: "graph.microsoft.com" } && request.Method == HttpMethod.Get) return await CalendarViewAsync(request);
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
