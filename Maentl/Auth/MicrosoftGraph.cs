using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BL.Microsoft365;

namespace Maentl.Auth
{
    /// <summary>
    /// Reads at Microsoft Graph. Two requests exist here, both GET and both about the person the token belongs
    /// to: their calendar view, and what is in their sent items. Private appointments are left out by Microsoft,
    /// so their titles never reach us. For mail Microsoft has no such filter within the permission we ask for.
    /// </summary>
    public sealed class MicrosoftGraph(ILogger<MicrosoftGraph> log, HttpMessageHandler? inner = null) : ICalendarSource, ISentMailSource
    {
        private const string CalendarAddress = "https://graph.microsoft.com/v1.0/me/calendarView";
        private const string SentAddress = "https://graph.microsoft.com/v1.0/me/mailFolders/sentitems/messages";
        private const string CalendarFields = "id,subject,start,end,isAllDay,isCancelled,isOrganizer,responseStatus,sensitivity,showAs,attendees,organizer";
        private const string SentFields = "id,subject,createdDateTime,sentDateTime,toRecipients,ccRecipients,bccRecipients";
        private const string Filter = "sensitivity eq 'normal' and isCancelled eq false and isAllDay eq false";
        private const int PageSize = 100;
        private const int MaxPages = 5;

        private readonly HttpClient _client = new(inner ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, // the token goes to this one address and nowhere else
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            Timeout = TimeSpan.FromSeconds(10), // someone is waiting for their inbox
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };

        public Task<IReadOnlyList<Appointment>> ReadAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default) =>
            AllAsync(accessToken, $"{CalendarAddress}?startDateTime={Utc(from)}&endDateTime={Utc(to)}&$orderby=start/dateTime&$select={CalendarFields}&$filter={Uri.EscapeDataString(Filter)}", Read, ct);

        public Task<IReadOnlyList<SentMail>> ReadSentAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default) =>
            AllAsync(accessToken, $"{SentAddress}?$orderby=sentDateTime&$select={SentFields}&$filter={Uri.EscapeDataString($"sentDateTime ge {Utc(from)} and sentDateTime lt {Utc(to)}")}", ReadMail, ct);

        /// <summary>All pages, or an exception.</summary>
        private async Task<IReadOnlyList<T>> AllAsync<T>(string accessToken, string address, Func<JsonElement, T> read, CancellationToken ct)
        {
            var all = new List<T>();
            try
            {
                for (var page = 0; page < MaxPages; page++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"{address}&$top={PageSize}&$skip={page * PageSize}");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.TryAddWithoutValidation("Prefer", "IdType=\"ImmutableId\", outlook.timezone=\"UTC\"");
                    using var response = await _client.SendAsync(request, ct);
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        log.LogWarning("Microsoft refused to read {What}: {Status}", typeof(T).Name, (int)response.StatusCode);
                        throw new MicrosoftUnavailableException(refused: response.StatusCode == HttpStatusCode.Unauthorized);
                    }
                    using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    all.AddRange(json.RootElement.GetProperty("value").EnumerateArray().Select(read));
                    // Its address for the next page is not followed: we only ever call our own.
                    if (!json.RootElement.TryGetProperty("@odata.nextLink", out _)) return all;
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException
                                      || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The type only: a message could hold what was in the calendar or mail.
                log.LogWarning("Reading {What} failed: {Type}", typeof(T).Name, e.GetType().Name);
                throw new MicrosoftUnavailableException();
            }
            log.LogWarning("More than {Max} of {What} in one day.", PageSize * MaxPages, typeof(T).Name);
            throw new MicrosoftUnavailableException();
        }

        private static string Utc(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        private static Appointment Read(JsonElement e)
        {
            var organizer = e.GetProperty("isOrganizer").GetBoolean();
            var others = e.GetProperty("attendees").EnumerateArray()
                .Where(a => Text(a, "type") != "resource")
                .Select(EmailAddress);
            if (!organizer && e.TryGetProperty("organizer", out var by) && by.ValueKind == JsonValueKind.Object) others = others.Append(EmailAddress(by));
            return new Appointment(
                e.GetProperty("id").GetString() is { Length: > 0 } id ? id : throw new FormatException(),
                Text(e, "subject"), Time(e.GetProperty("start")), Time(e.GetProperty("end")),
                e.GetProperty("isAllDay").GetBoolean(), e.GetProperty("isCancelled").GetBoolean(), organizer,
                Text(e.GetProperty("responseStatus"), "response") ?? "", Text(e, "sensitivity") ?? "", Text(e, "showAs") ?? "",
                others.OfType<string>().ToList());
        }

        private static SentMail ReadMail(JsonElement e) => new(
            e.GetProperty("id").GetString() is { Length: > 0 } id ? id : throw new FormatException(),
            Text(e, "subject"), e.GetProperty("createdDateTime").GetDateTimeOffset().UtcDateTime, e.GetProperty("sentDateTime").GetDateTimeOffset().UtcDateTime,
            Text(e, "@odata.type") is null or "#microsoft.graph.message", // every other kind is an invitation or an answer to one
            new[] { "toRecipients", "ccRecipients", "bccRecipients" }.SelectMany(name => e.GetProperty(name).EnumerateArray()).Select(EmailAddress).OfType<string>().ToList());

        private static string? EmailAddress(JsonElement person) =>
            person.TryGetProperty("emailAddress", out var mail) && mail.ValueKind == JsonValueKind.Object ? Text(mail, "address") : null;

        private static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static DateTime Time(JsonElement e) => Text(e, "timeZone") == "UTC"
            ? DateTime.Parse(Text(e, "dateTime") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            : throw new FormatException();
    }
}
