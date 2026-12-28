using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using BL.Clients;
using BL.Privacy;
using BL.Retention;
using BL.Suggestions;
using BL.Work;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Microsoft365
{
    /// <summary>One appointment as Microsoft describes it. The words are Microsoft's own (lower case).</summary>
    /// <param name="Others">The addresses of everyone else in it, rooms left out.</param>
    public sealed record Appointment(
        string Id, string? Subject, DateTime Start, DateTime End, bool AllDay, bool Cancelled, bool Organizer,
        string Response, string Sensitivity, string ShowAs, IReadOnlyList<string> Others);

    /// <param name="Refused">Microsoft no longer accepts this access token.</param>
    public sealed class CalendarUnavailableException(bool refused = false) : Exception("The calendar could not be read.")
    {
        public bool Refused { get; } = refused;
    }

    /// <summary>Reads appointments, and nothing else, with one person's access token.</summary>
    public interface ICalendarSource
    {
        /// <summary>All appointments that touch the period, or a CalendarUnavailableException: never a part of them.</summary>
        Task<IReadOnlyList<Appointment>> ReadAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default);
    }

    /// <summary>Which appointments count as time spent. The rest is never stored.</summary>
    public static class Meetings
    {
        /// <summary>With others: a stretch of its own, before what the screen shows.</summary>
        public const string Meeting = "Meeting";

        /// <summary>Only yourself: a plan. It never replaces measured work.</summary>
        public const string Own = "Appointment";

        public static bool Counts(Appointment a, DateTime now) =>
            a.Sensitivity == "normal" // anything the person marked (private, personal, confidential) is theirs
            && !a.Cancelled && !a.AllDay
            && a.ShowAs is not ("free" or "oof")
            && (a.Organizer || a.Response == "accepted") // invited is not attended
            && a.End > a.Start && a.End - a.Start <= TimeSpan.FromHours(24)
            && a.End <= now; // over: planned time is not spent yet

        public static string Kind(Appointment a) => !a.Organizer || a.Others.Count > 0 ? Meeting : Own;

        public static bool IsOwn(ActivityEvent a) => a.Source == ActivitySource.Calendar && a.App == Own;
    }

    /// <summary>
    /// Opening a day, refreshing it and new activity all build it again. Within this time that uses what
    /// was read a moment ago instead of asking Microsoft each time.
    /// </summary>
    public sealed class CalendarReads(TimeProvider clock, TimeSpan? interval = null)
    {
        private readonly TimeSpan _interval = interval ?? TimeSpan.FromSeconds(30);
        private readonly ConcurrentDictionary<(Guid Connection, DateTime Since, DateOnly Day), (DateTimeOffset At, CalendarRead Result)> _last = new();

        public CalendarRead? Recent(MicrosoftAccount365 account, DateOnly day) =>
            _last.TryGetValue((account.Id, account.ConnectedAt, day), out var last) && clock.GetUtcNow() - last.At < _interval ? last.Result : null;

        public void Remember(MicrosoftAccount365 account, DateOnly day, CalendarRead result)
        {
            var now = clock.GetUtcNow();
            if (_last.Count > 1000)
                foreach (var (key, value) in _last)
                    if (now - value.At >= _interval) _last.TryRemove(key, out _);
            _last[(account.Id, account.ConnectedAt, day)] = (now, result);
        }
    }

    public interface ICalendarService
    {
        /// <summary>Brings the signed-in user's stored meetings of a day in line with their calendar. Never fails because of Microsoft.</summary>
        Task<CalendarRead> ReadDayAsync(DateOnly day, CancellationToken ct = default);
    }

    /// <summary>
    /// Turns the meetings in someone's own calendar into captured activity.
    /// - Only while they look at that day themselves: no background job opens calendars.
    /// - Stored: time, title, and those addresses that belong to a client of the firm. Other attendees are not kept.
    /// - An appointment with nobody else in it is stored only when it is recognisably for a client.
    /// - Paused time, deleted appointments and days the firm no longer keeps stay out.
    /// </summary>
    public sealed class CalendarService(
        MaentlDbContext db, ITenantProvider tenant, IMicrosoft365Service microsoft, ICalendarSource source,
        IActivityRetentionService retention, CalendarReads reads, TimeProvider clock) : ICalendarService
    {
        private const int MaxSignals = 20;

        public async Task<CalendarRead> ReadDayAsync(DateOnly day, CancellationToken ct = default)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var (from, to) = FirmClock.Day(day);
            var cutoff = await retention.CutoffAsync(now);
            if (from > now || to <= cutoff) return CalendarRead.NotConnected; // nothing to read for this day

            var account = await microsoft.GetAccountAsync(ct);
            if (account is null) return CalendarRead.NotConnected;
            if (account.ReconnectNeeded) return CalendarRead.ReconnectNeeded;
            if (reads.Recent(account, day) is { } recent) return recent;

            var (result, appointments) = await FetchAsync(from, to, ct);
            if (appointments is not null)
                await StoreAsync(account, appointments.Where(a => a.Start >= from && a.Start < to && a.Start >= cutoff && Meetings.Counts(a, now)).ToList(), from, to, ct);
            reads.Remember(account, day, result);
            return result;
        }

        private async Task<(CalendarRead, IReadOnlyList<Appointment>?)> FetchAsync(DateTime from, DateTime to, CancellationToken ct)
        {
            try
            {
                if (await microsoft.AccessAsync(renew: false, ct) is not { } token) return (CalendarRead.ReconnectNeeded, null);
                try
                {
                    return (CalendarRead.Read, await source.ReadAsync(token, from, to, ct));
                }
                catch (CalendarUnavailableException e) when (e.Refused)
                {
                    // Withdrawn at Microsoft while our copy still looked valid: a new token tells.
                    if (await microsoft.AccessAsync(renew: true, ct) is not { } renewed) return (CalendarRead.ReconnectNeeded, null);
                    return (CalendarRead.Read, await source.ReadAsync(renewed, from, to, ct));
                }
            }
            catch (Exception e) when (e is CalendarUnavailableException or DomainException)
            {
                return (CalendarRead.Unavailable, null);
            }
        }

        private Task<bool> StoreAsync(MicrosoftAccount365 account, List<Appointment> appointments, DateTime from, DateTime to, CancellationToken ct)
        {
            var me = CurrentUser.Id(tenant);
            return db.InUserLockAsync(me, async () =>
            {
                // Disconnected while Microsoft was answering: then nothing of the answer is kept.
                if (await microsoft.GetAccountAsync(ct) is not { } still || still.Id != account.Id || still.ConnectedAt != account.ConnectedAt) return false;

                var rules = await ClientRulesLoader.LoadAsync(db, me);
                var pauses = await db.CapturePauses.AsNoTracking().Where(p => p.UserId == me).ToListAsync(ct);
                var wanted = appointments.SelectMany(a => Blocks(a, me, rules, pauses)).DistinctBy(b => b.ContentHash).ToList();
                var keys = wanted.Select(b => b.ContentHash!).ToList();

                var forgotten = (await db.ForgottenAppointments.Where(f => f.UserId == me && keys.Contains(f.KeyHash)).Select(f => f.KeyHash).ToListAsync(ct)).ToHashSet();
                var stored = await db.ActivityEvents
                    .Where(a => a.UserId == me && a.Source == ActivitySource.Calendar
                                && ((a.StartedAt >= from && a.StartedAt < to) || keys.Contains(a.ContentHash!))).ToListAsync(ct);

                // What the person already decided on stays as it was then.
                var ids = stored.Select(a => a.Id).ToList();
                var decided = (await db.Suggestions.AsNoTracking()
                        .Where(s => s.UserId == me && (s.Status != SuggestionStatus.Open || s.EditedByUser) && s.ActivityEventIds.Any(i => ids.Contains(i)))
                        .Select(s => s.ActivityEventIds).ToListAsync(ct)).SelectMany(i => i).ToHashSet();

                var known = stored.ToDictionary(a => a.ContentHash!);
                foreach (var block in wanted.Where(b => !forgotten.Contains(b.ContentHash!)))
                {
                    if (!known.Remove(block.ContentHash!, out var old)) db.ActivityEvents.Add(block);
                    else if (!decided.Contains(old.Id))
                    {
                        (old.StartedAt, old.EndedAt, old.App, old.Title) = (block.StartedAt, block.EndedAt, block.App, block.Title);
                        if (!old.Signals.SequenceEqual(block.Signals)) old.Signals = block.Signals;
                    }
                }
                // Cancelled, declined, moved to another day or made private since: gone here too.
                db.ActivityEvents.RemoveRange(known.Values.Where(a => !decided.Contains(a.Id)));
                await db.SaveChangesAsync(ct);
                return true;
            });
        }

        private static IEnumerable<ActivityEvent> Blocks(Appointment a, Guid me, AttributionRules rules, List<CapturePause> pauses)
        {
            var parts = PausedTime.Outside(a.Start, a.End, pauses);
            for (var i = 0; i < parts.Count; i++)
            {
                var block = new ActivityEvent
                {
                    UserId = me,
                    Source = ActivitySource.Calendar,
                    StartedAt = parts[i].Start,
                    EndedAt = parts[i].End,
                    App = Meetings.Kind(a),
                    Title = Title(a.Subject),
                    Signals = rules.SignalsOf(a.Others).Take(MaxSignals).ToList(),
                    ContentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"calendar|{a.Id}|{i}"))),
                };
                if (!Meetings.IsOwn(block) || rules.Attribute(block).ClientId is not null) yield return block;
            }
        }

        private static string? Title(string? subject)
        {
            if (string.IsNullOrWhiteSpace(subject)) return null;
            var line = ClientRules.RedactBsns(new string(subject.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim());
            if (line is not { Length: > 500 }) return line;
            return line[..(char.IsHighSurrogate(line[499]) ? 499 : 500)];
        }
    }
}
