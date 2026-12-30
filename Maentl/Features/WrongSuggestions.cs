using System.Text.Json;
using System.Text.Json.Serialization;
using BL.Suggestions;
using Enums;
using Maentl.Auth;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Features
{
    public enum WrongReason
    {
        WrongClient,
        WrongDossier,
        WrongTime,
        ShouldBeSplit,
        NotWork,
        SomethingElse,
    }

    /// <summary>
    /// "This is wrong" on a suggestion, for the pilot. Off unless Features:WrongSuggestion is true, and off means that
    /// its addresses do not exist. Kept: how often each reason was given per source, for the whole server. Not who, which firm,
    /// when, or about what. Nothing in the database.
    ///
    /// To take it out: README, "The button This is wrong".
    /// </summary>
    public static class WrongSuggestions
    {
        public const string Feature = "WrongSuggestion";
        /// <summary>A person has at most a few dozen suggestions a day.</summary>
        public const int PerPersonPerDay = 100;

        public static bool IsOn(IConfiguration config) => config.GetValue($"Features:{Feature}", false);

        /// <summary>Anything else in it is refused.</summary>
        [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
        public sealed record Request(WrongReason? Reason);
        public sealed record Preview(ReportSource Source);

        public static void MapWrongSuggestions(this WebApplication app)
        {
            if (!IsOn(app.Configuration)) return;
            var file = app.Configuration["Features:WrongSuggestionFile"];
            if (string.IsNullOrWhiteSpace(file))
                file = OpenIddictSetup.IsLocal(app.Environment)
                    ? Path.Combine(Path.GetTempPath(), "midiora-wrong-suggestions.json")
                    : throw new InvalidOperationException("Features:WrongSuggestionFile is not set (where the counts are kept).");
            var counts = new WrongSuggestionCounts(file, app.Services.GetRequiredService<TimeProvider>());

            var group = app.MapGroup("/api/wrong-suggestions").RequireAuthorization(new RequirePermissionAttribute(Permission.OwnWork)).ExcludeFromDescription();
            // What the person sees before sending is what the server works out, not a guess of the web app.
            group.MapGet("/{id:guid}", async (Guid id, MaentlDbContext db, ITenantProvider tenant) =>
                await SourceAsync(db, tenant, id) is { } source ? Results.Ok(new Preview(source)) : NotFound());
            group.MapPost("/{id:guid}", async (Guid id, [FromBody] Request request, MaentlDbContext db, ITenantProvider tenant, CancellationToken ct) =>
            {
                if (request.Reason is not { } reason || !Enum.IsDefined(reason)) return Results.Problem(title: "Pick a reason.", statusCode: StatusCodes.Status400BadRequest);
                if (await SourceAsync(db, tenant, id) is not { } source) return NotFound();
                return await counts.AddAsync(tenant.UserId!.Value, id, reason, source, ct)
                    ? Results.NoContent()
                    : Results.Problem(title: "That is enough for today. Thank you.", statusCode: StatusCodes.Status429TooManyRequests);
            });
        }

        private static IResult NotFound() => Results.Problem(title: "Suggestion not found.", statusCode: StatusCodes.Status404NotFound);

        /// <summary>Only for the person's own suggestion that is still open.</summary>
        private static async Task<ReportSource?> SourceAsync(MaentlDbContext db, ITenantProvider tenant, Guid id)
        {
            var me = tenant.UserId!.Value;
            var found = await db.Suggestions.AsNoTracking().Where(s => s.Id == id && s.UserId == me && s.Status == SuggestionStatus.Open)
                .Select(s => new { s.StartedAt, s.EndedAt, s.ActivityEventIds }).FirstOrDefaultAsync();
            if (found is null) return null;
            var activities = await db.ActivityEvents.AsNoTracking().Where(a => a.UserId == me && found.ActivityEventIds.Contains(a.Id))
                .Select(a => new { a.Source, a.StartedAt, a.EndedAt }).ToListAsync();
            return PilotReport.SourceOf(activities.Select(a => (a.Source, Minutes(a.StartedAt, a.EndedAt, found.StartedAt, found.EndedAt))));
        }

        private static double Minutes(DateTime start, DateTime? end, DateTime from, DateTime to) =>
            Math.Max(0, ((end < to ? end.Value : to) - (start > from ? start : from)).TotalMinutes);
    }

    /// <summary>
    /// One small file that cannot grow: a number per reason and source. Who already sent what today is only in memory, so that
    /// one suggestion counts once. For one API instance.
    /// </summary>
    public sealed class WrongSuggestionCounts(string path, TimeProvider time)
    {
        private const int MaxFile = 64 * 1024;
        private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true };

        private readonly SemaphoreSlim _one = new(1, 1);
        private readonly Dictionary<Guid, HashSet<Guid>> _today = [];
        private DateOnly _day;

        /// <summary>False when this person sent too many today.</summary>
        public async Task<bool> AddAsync(Guid person, Guid suggestion, WrongReason reason, ReportSource source, CancellationToken ct)
        {
            await _one.WaitAsync(ct);
            try
            {
                var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
                if (today != _day) { _today.Clear(); _day = today; }
                if (!_today.TryGetValue(person, out var sent)) _today[person] = sent = [];
                if (sent.Contains(suggestion)) return true;
                if (sent.Count >= WrongSuggestions.PerPersonPerDay) return false;

                var counts = await ReadAsync();
                var key = $"{reason} / {source}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
                // Next to it first, so that a crash half way leaves the old numbers. Not stopped half way by a closed browser either.
                await File.WriteAllTextAsync(path + ".new", JsonSerializer.Serialize(counts, Readable), CancellationToken.None);
                File.Move(path + ".new", path, overwrite: true);
                sent.Add(suggestion);
                return true;
            }
            finally
            {
                _one.Release();
            }
        }

        private async Task<SortedDictionary<string, long>> ReadAsync()
        {
            var file = new FileInfo(path);
            if (!file.Exists) return new(StringComparer.Ordinal);
            if (file.Length > MaxFile) throw new InvalidDataException("The file with counts of wrong suggestions is not ours: too big.");
            return new(JsonSerializer.Deserialize<Dictionary<string, long>>(await File.ReadAllTextAsync(path)) ?? [], StringComparer.Ordinal);
        }
    }
}
