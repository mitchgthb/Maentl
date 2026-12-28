using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BL.Microsoft365;

namespace Maentl.Auth
{
    /// <summary>
    /// Reads appointments at Microsoft Graph. One request exists here: GET the calendar view of the person
    /// the token belongs to. Private appointments are left out by Microsoft, so their titles never reach us.
    /// </summary>
    public sealed class MicrosoftCalendar(ILogger<MicrosoftCalendar> log, HttpMessageHandler? inner = null) : ICalendarSource
    {
        private const string Address = "https://graph.microsoft.com/v1.0/me/calendarView";
        private const string Fields = "id,subject,start,end,isAllDay,isCancelled,isOrganizer,responseStatus,sensitivity,showAs,attendees,organizer";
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

        public async Task<IReadOnlyList<Appointment>> ReadAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default)
        {
            var all = new List<Appointment>();
            try
            {
                for (var page = 0; page < MaxPages; page++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get,
                        $"{Address}?startDateTime={Utc(from)}&endDateTime={Utc(to)}&$top={PageSize}&$skip={page * PageSize}&$orderby=start/dateTime&$select={Fields}&$filter={Uri.EscapeDataString(Filter)}");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.TryAddWithoutValidation("Prefer", "IdType=\"ImmutableId\", outlook.timezone=\"UTC\"");
                    using var response = await _client.SendAsync(request, ct);
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        log.LogWarning("Microsoft refused to read a calendar: {Status}", (int)response.StatusCode);
                        throw new CalendarUnavailableException(refused: response.StatusCode == HttpStatusCode.Unauthorized);
                    }
                    using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    all.AddRange(json.RootElement.GetProperty("value").EnumerateArray().Select(Read));
                    // Its address for the next page is not followed: we only ever call our own.
                    if (!json.RootElement.TryGetProperty("@odata.nextLink", out _)) return all;
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException
                                      || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The type only: a message could hold what was in the calendar.
                log.LogWarning("Reading a calendar failed: {Type}", e.GetType().Name);
                throw new CalendarUnavailableException();
            }
            log.LogWarning("A calendar has more than {Max} appointments in one day.", PageSize * MaxPages);
            throw new CalendarUnavailableException();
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

        private static string? EmailAddress(JsonElement person) =>
            person.TryGetProperty("emailAddress", out var mail) && mail.ValueKind == JsonValueKind.Object ? Text(mail, "address") : null;

        private static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static DateTime Time(JsonElement e) => Text(e, "timeZone") == "UTC"
            ? DateTime.Parse(Text(e, "dateTime") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            : throw new FormatException();
    }
}
