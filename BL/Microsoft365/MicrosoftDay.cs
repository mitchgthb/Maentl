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
    /// <param name="Refused">Microsoft no longer accepts this access token.</param>
    public sealed class MicrosoftUnavailableException(bool refused = false) : Exception("Microsoft 365 could not be read.")
    {
        public bool Refused { get; } = refused;
    }

    /// <summary>What came of reading a day: the calendar and the sent mail can fail apart.</summary>
    public sealed record MicrosoftDay(MicrosoftRead Calendar, MicrosoftRead Mail);

    /// <summary>
    /// Opening a day, refreshing it and new activity all build it again. Within this time that uses what
    /// was read a moment ago instead of asking Microsoft each time.
    /// </summary>
    public sealed class MicrosoftReads(TimeProvider clock, TimeSpan? interval = null)
    {
        private readonly TimeSpan _interval = interval ?? TimeSpan.FromSeconds(30);
        private readonly ConcurrentDictionary<(Guid Connection, DateTime Since, DateOnly Day), (DateTimeOffset At, MicrosoftDay Result)> _last = new();

        public MicrosoftDay? Recent(MicrosoftAccount365 account, DateOnly day) =>
            _last.TryGetValue((account.Id, account.ConnectedAt, day), out var last) && clock.GetUtcNow() - last.At < _interval ? last.Result : null;

        public void Remember(MicrosoftAccount365 account, DateOnly day, MicrosoftDay result)
        {
            var now = clock.GetUtcNow();
            if (_last.Count > 1000)
                foreach (var (key, value) in _last)
                    if (now - value.At >= _interval) _last.TryRemove(key, out _);
            _last[(account.Id, account.ConnectedAt, day)] = (now, result);
        }
    }

    public interface IMicrosoftDayService
    {
        /// <summary>Brings what is stored of the signed-in user's meetings and sent mail of a day in line with Microsoft. Never fails because of Microsoft.</summary>
        Task<MicrosoftDay> ReadDayAsync(DateOnly day, CancellationToken ct = default);
    }

    /// <summary>
    /// Turns the meetings in someone's own calendar and the mail they sent into captured activity.
    /// - Only while they look at that day themselves: no background job opens calendars or mailboxes.
    /// - Stored: time, title or subject, and those addresses that belong to a client of the firm. Others are not kept.
    /// - An appointment with nobody else in it, and any message, is stored only when it is recognisably for a
    ///   client. Microsoft does not tell us which messages are marked private.
    /// - Paused time, what was deleted here and days the firm no longer keeps stay out.
    /// </summary>
    public sealed class MicrosoftDayService(
        MaentlDbContext db, ITenantProvider tenant, IMicrosoft365Service microsoft, ICalendarSource calendar, ISentMailSource mail,
        IActivityRetentionService retention, MicrosoftReads reads, TimeProvider clock) : IMicrosoftDayService
    {
        private const int MaxSignals = 20;

        private static readonly MicrosoftDay NotConnected = new(MicrosoftRead.NotConnected, MicrosoftRead.NotConnected);
        private static readonly MicrosoftDay Reconnect = new(MicrosoftRead.ReconnectNeeded, MicrosoftRead.ReconnectNeeded);

        public async Task<MicrosoftDay> ReadDayAsync(DateOnly day, CancellationToken ct = default)
        {
            var (from, to) = FirmClock.Day(day);
            var now = clock.GetUtcNow().UtcDateTime;
            var cutoff = await retention.CutoffAsync(now);
            if (from > now || to <= cutoff) return NotConnected; // nothing to read for this day

            var account = await microsoft.GetAccountAsync(ct);
            if (account is null) return NotConnected;
            if (account.ReconnectNeeded) return Reconnect;
            if (reads.Recent(account, day) is { } recent) return recent;

            var (result, appointments, sent) = await FetchAsync(from, to, ct);
            if (appointments is not null || sent is not null)
                await StoreAsync(account,
                    appointments?.Where(a => a.Start >= from && a.Start < to && a.Start >= cutoff && Meetings.Counts(a, now)).ToList(),
                    sent?.Where(m => m.Sent >= from && m.Sent < to && m.Sent >= cutoff && m.Sent <= now).ToList(),
                    from > cutoff ? from : cutoff, from, to, ct);
            reads.Remember(account, day, result);
            return result;
        }

        /// <summary>Both at once. When one fails the other still counts.</summary>
        private async Task<(MicrosoftDay, IReadOnlyList<Appointment>?, IReadOnlyList<SentMail>?)> FetchAsync(DateTime from, DateTime to, CancellationToken ct)
        {
            try
            {
                for (var renew = false; ; renew = true)
                {
                    if (await microsoft.AccessAsync(renew, ct) is not { } token) return (Reconnect, null, null);
                    var appointments = TryAsync(calendar.ReadAsync(token, from, to, ct));
                    var sent = TryAsync(mail.ReadSentAsync(token, from, to, ct));
                    await Task.WhenAll(appointments, sent);
                    // Withdrawn at Microsoft while our copy still looked valid: a new token tells.
                    if (!renew && ((await appointments).Refused || (await sent).Refused)) continue;
                    return (new MicrosoftDay(State(await appointments), State(await sent)), (await appointments).Found, (await sent).Found);
                }
            }
            catch (DomainException)
            {
                return (new MicrosoftDay(MicrosoftRead.Unavailable, MicrosoftRead.Unavailable), null, null);
            }
        }

        private static async Task<(IReadOnlyList<T>? Found, bool Refused)> TryAsync<T>(Task<IReadOnlyList<T>> read)
        {
            try { return (await read, false); }
            catch (MicrosoftUnavailableException e) { return (null, e.Refused); }
        }

        private static MicrosoftRead State<T>((IReadOnlyList<T>? Found, bool Refused) read) => read.Found is null ? MicrosoftRead.Unavailable : MicrosoftRead.Read;

        /// <param name="appointments">Null: could not be read, so what is stored stays. The same for sent mail.</param>
        private Task<bool> StoreAsync(MicrosoftAccount365 account, List<Appointment>? appointments, List<SentMail>? sent,
            DateTime earliest, DateTime from, DateTime to, CancellationToken ct)
        {
            var me = CurrentUser.Id(tenant);
            return db.InUserLockAsync(me, async () =>
            {
                // Disconnected while Microsoft was answering: then nothing of the answer is kept.
                if (await microsoft.GetAccountAsync(ct) is not { } still || still.Id != account.Id || still.ConnectedAt != account.ConnectedAt) return false;

                var rules = await ClientRulesLoader.LoadAsync(db, me);
                var pauses = await db.CapturePauses.AsNoTracking().Where(p => p.UserId == me).ToListAsync(ct);
                if (appointments is not null)
                {
                    var gone = await SaveAsync(me, ActivitySource.Calendar, appointments.SelectMany(a => Blocks(a, me, rules, pauses)), from, to, ct);
                    // Cancelled, declined, moved to another day or made private since: gone here too.
                    db.ActivityEvents.RemoveRange(gone);
                }
                if (sent is not null)
                {
                    // Sent stays sent: a message that was filed in a folder since is no longer in the answer, but it is kept.
                    var earlier = await db.ActivityEvents.Where(a => a.UserId == me && a.Source == ActivitySource.Mail && a.EndedAt >= from && a.EndedAt < to)
                        .Select(a => a.EndedAt!.Value).ToListAsync(ct);
                    var moments = sent.Select(m => m.Sent).Concat(earlier).Distinct().ToList();
                    await SaveAsync(me, ActivitySource.Mail, sent.Select(m => Block(m, moments, earliest, me, rules, pauses)).OfType<ActivityEvent>(), from, to, ct);
                }
                await db.SaveChangesAsync(ct);
                return true;
            });
        }

        /// <summary>Adds and updates, except what the person deleted or already decided on. Returns what is stored but no longer wanted.</summary>
        private async Task<List<ActivityEvent>> SaveAsync(Guid me, ActivitySource source, IEnumerable<ActivityEvent> blocks, DateTime from, DateTime to, CancellationToken ct)
        {
            var wanted = blocks.DistinctBy(b => b.ContentHash).ToList();
            var keys = wanted.Select(b => b.ContentHash!).ToList();
            var forgotten = (await db.ForgottenAppointments.Where(f => f.UserId == me && keys.Contains(f.KeyHash)).Select(f => f.KeyHash).ToListAsync(ct)).ToHashSet();
            var stored = await db.ActivityEvents
                .Where(a => a.UserId == me && a.Source == source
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
            return known.Values.Where(a => !decided.Contains(a.Id)).ToList();
        }

        /// <summary>Null for what is not kept: no client in it, sent while paused, or an invitation.</summary>
        private static ActivityEvent? Block(SentMail m, List<DateTime> moments, DateTime earliest, Guid me, AttributionRules rules, List<CapturePause> pauses)
        {
            if (!m.Message) return null;
            var parts = PausedTime.Outside(Mails.Start(m, moments, earliest), m.Sent, pauses);
            if (parts.Count == 0 || parts[^1].End != m.Sent) return null;
            var block = new ActivityEvent
            {
                UserId = me,
                Source = ActivitySource.Mail,
                StartedAt = parts[^1].Start,
                EndedAt = m.Sent,
                App = Mails.App,
                Title = Title(m.Subject),
                Signals = rules.SignalsOf(m.To).Take(MaxSignals).ToList(),
                ContentHash = Key($"mail|{m.Id}"),
            };
            return rules.Attribute(block).ClientId is null ? null : block;
        }

        private static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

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
                    ContentHash = Key($"calendar|{a.Id}|{i}"),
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
