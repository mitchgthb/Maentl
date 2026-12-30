using System.Linq.Expressions;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Suggestions
{
    /// <summary>Days as the firm sees them: Dutch firms, Dutch time.</summary>
    public static class FirmClock
    {
        public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

        public static DateOnly Today => LocalDate(DateTime.UtcNow);

        public static DateOnly LocalDate(DateTime utc) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone));

        /// <summary>The day from local midnight to local midnight, in UTC (23 or 25 hours on DST days).</summary>
        public static (DateTime From, DateTime To) Day(DateOnly day) =>
            (ToUtc(day.ToDateTime(TimeOnly.MinValue)), ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue)));

        /// <summary>A time on the clock in UTC; null for the hour that is skipped when summer time starts.</summary>
        public static DateTime? At(DateOnly day, TimeOnly time) =>
            Zone.IsInvalidTime(day.ToDateTime(time)) ? null : ToUtc(day.ToDateTime(time));

        private static DateTime ToUtc(DateTime local) =>
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);
    }

    public interface ISuggestionService
    {
        Task<IReadOnlyList<SuggestionResponse>> ListMineAsync(DateOnly? day, SuggestionStatus? status);
        Task<SuggestionBuildResult> BuildMineAsync(DateOnly day);
        Task<TimeEntryResponse> AcceptAsync(Guid id, AcceptSuggestionRequest request);
        Task<IReadOnlyList<SuggestionResponse>> SplitAsync(Guid id, int minutes);
        Task RejectAsync(Guid id);

        /// <summary>Deletes one captured block of the signed-in user, and what was suggested from it.</summary>
        Task DeleteActivityAsync(Guid id);

        /// <summary>The same for everything that started in a period. Returns how many blocks went.</summary>
        Task<int> DeleteActivitiesAsync(DateTime from, DateTime to);

        /// <summary>Forgets everything the signed-in user's inbox learned from their bookings. Those stay.</summary>
        Task ForgetLearnedAsync();
    }

    /// <summary>
    /// The timesheet inbox. Suggestions are personal: only the employee they belong to sees and
    /// decides on them. Building a day's suggestions replaces the open ones that no longer fit and
    /// never touches what the user decided (accepted, rejected or split). Nothing becomes time
    /// without the user's click ("suggest, never submit").
    /// </summary>
    public sealed class SuggestionService(MaentlDbContext db, ITenantProvider tenant, ITimeEntryService timeEntries) : ISuggestionService
    {
        public async Task<IReadOnlyList<SuggestionResponse>> ListMineAsync(DateOnly? day, SuggestionStatus? status)
        {
            var userId = UserId;
            var query = db.Suggestions.AsNoTracking().Where(s => s.UserId == userId && (status == null || s.Status == status));
            if (day is { } d)
            {
                var (from, to) = FirmClock.Day(d);
                query = query.Where(s => s.StartedAt >= from && s.StartedAt < to);
            }
            var list = await query.OrderBy(s => s.StartedAt).Take(500).ToListAsync();
            return await ToResponsesAsync(list);
        }

        public async Task<SuggestionBuildResult> BuildMineAsync(DateOnly day)
        {
            if (day > FirmClock.Today) throw DomainException.Invalid("Suggestions are only made for today and earlier days.");
            var userId = UserId;
            var (from, to) = FirmClock.Day(day);

            return await db.InUserLockAsync(userId, async () =>
            {
                // Activities can start before midnight and run into the day: look back the longest an activity can last.
                var activities = await db.ActivityEvents.AsNoTracking()
                    .Where(a => a.UserId == userId && a.StartedAt >= from.AddHours(-24) && a.StartedAt < to && a.EndedAt != null)
                    .OrderBy(a => a.StartedAt).Take(20_000).ToListAsync();
                var existing = await db.Suggestions
                    .Where(s => s.UserId == userId && s.StartedAt < to && s.EndedAt > from)
                    .ToListAsync();

                // What the user decided on is not suggested again.
                var decided = existing.Where(s => s.Status != SuggestionStatus.Open || s.EditedByUser).ToList();
                var rules = await ClientRulesLoader.LoadAsync(db, userId);
                var timeline = Timeline.Without(MailTime.Assign(Timeline.Build(activities, from, to), activities, rules), segment =>
                    decided.Where(s => s.ActivityEventIds.Contains(segment.Activity.Id) || (segment.Measured is { } m && s.ActivityEventIds.Contains(m.Id)))
                        .Select(s => (s.StartedAt, s.EndedAt)));
                var planned = SuggestionPlanner.Plan(timeline, rules);

                var dossierIds = planned.Where(p => p.Dossier is not null).Select(p => p.Dossier!.Id).Distinct().ToList();
                var dossiers = await db.Dossiers.Include(d => d.ServiceType!.Prices).Where(d => dossierIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);

                var fees = await DossierFees.LoadAsync(db, dossierIds);

                var replaceable = existing.Where(s => s.Status == SuggestionStatus.Open && !s.EditedByUser).ToList();
                int created = 0, kept = 0;
                foreach (var p in planned)
                {
                    var dossier = p.Dossier is null ? null : dossiers[p.Dossier.Id];
                    var same = replaceable.FirstOrDefault(s =>
                        s.StartedAt == p.Start && s.EndedAt == p.End && s.ClientId == p.ClientId && s.DossierId == dossier?.Id && s.Minutes == p.Minutes);
                    var suggestion = same ?? new Suggestion { UserId = userId };
                    suggestion.StartedAt = p.Start;
                    suggestion.EndedAt = p.End;
                    suggestion.Minutes = p.Minutes;
                    suggestion.ActivityEventIds = [.. p.ActivityEventIds];
                    suggestion.ClientId = p.ClientId;
                    suggestion.DossierId = dossier?.Id;
                    suggestion.ServiceTypeId = dossier?.ServiceTypeId;
                    suggestion.SuggestedCharge = Charge.ForSuggestion(dossier, p.Minutes, FirmClock.LocalDate(p.Start), fees);
                    suggestion.Confidence = p.Confidence;
                    suggestion.Reason = p.Reason;

                    if (same is not null) { replaceable.Remove(same); kept++; }
                    else { db.Suggestions.Add(suggestion); created++; }
                }
                db.Suggestions.RemoveRange(replaceable);
                await db.SaveChangesAsync();
                return new SuggestionBuildResult(day, created, kept, replaceable.Count);
            });
        }

        public async Task<TimeEntryResponse> AcceptAsync(Guid id, AcceptSuggestionRequest request)
        {
            var userId = UserId;
            return await db.InUserLockAsync(userId, async () =>
            {
                var suggestion = await OwnOpenAsync(id, userId);

                var dossierId = request.DossierId;
                var serviceTypeId = dossierId is null ? request.ServiceTypeId : null;
                var basis = request.ChargeBasis;
                if (basis is null && dossierId is not null)
                    basis = await db.Dossiers.Where(d => d.Id == dossierId).Select(d => (ChargeBasis?)d.ChargeBasis).FirstOrDefaultAsync();

                suggestion.Status = SuggestionStatus.Accepted;
                if (dossierId is not null)
                {
                    var clientId = await db.Dossiers.Where(d => d.Id == dossierId).Select(d => (Guid?)d.ClientId).FirstOrDefaultAsync();
                    await BookingMemory.MoveAsync(db, suggestion, from: null, to: clientId);
                }
                // One SaveChanges for both: the entry and the accepted suggestion, or neither.
                return await timeEntries.CreateAsync(new TimeEntryRequest
                {
                    DossierId = dossierId,
                    ServiceTypeId = serviceTypeId,
                    WorkDate = FirmClock.LocalDate(suggestion.StartedAt),
                    ActualMinutes = request.ActualMinutes ?? suggestion.Minutes,
                    ChargeBasis = basis ?? ChargeBasis.Hourly,
                    IsBillable = request.IsBillable,
                    Description = request.Description,
                }, suggestion.Id, request.Confirm);
            });
        }

        public async Task<IReadOnlyList<SuggestionResponse>> SplitAsync(Guid id, int minutes)
        {
            var userId = UserId;
            var parts = await db.InUserLockAsync(userId, async () =>
            {
                var original = await OwnOpenAsync(id, userId);
                if (minutes < 1 || minutes >= original.Minutes)
                    throw DomainException.Invalid($"Split off between 1 and {original.Minutes - 1} minutes.");

                // Both parts cover the same stretch and activities; the minutes add up to the original.
                var rest = new Suggestion
                {
                    UserId = userId,
                    StartedAt = original.StartedAt,
                    EndedAt = original.EndedAt,
                    Minutes = minutes,
                    ActivityEventIds = [.. original.ActivityEventIds],
                    Confidence = 0,
                    Reason = "Split off by you",
                    EditedByUser = true,
                };
                original.Minutes -= minutes;
                original.EditedByUser = true;
                var dossier = await db.Dossiers.AsNoTracking().Include(d => d.ServiceType!.Prices).FirstOrDefaultAsync(d => d.Id == original.DossierId);
                original.SuggestedCharge = Charge.ForSuggestion(dossier, original.Minutes, FirmClock.LocalDate(original.StartedAt),
                    await DossierFees.LoadAsync(db, dossier is null ? [] : [dossier.Id]));
                db.Suggestions.Add(rest);
                await db.SaveChangesAsync();
                return new List<Suggestion> { original, rest };
            });
            return await ToResponsesAsync(parts);
        }

        public async Task RejectAsync(Guid id)
        {
            var userId = UserId;
            await db.InUserLockAsync(userId, async () =>
            {
                var suggestion = await OwnOpenAsync(id, userId);
                suggestion.Status = SuggestionStatus.Rejected;
                await db.SaveChangesAsync();
                return true;
            });
        }

        public async Task DeleteActivityAsync(Guid id)
        {
            if (await DeleteActivitiesAsync(a => a.Id == id) == 0) throw DomainException.NotFound("Activity");
        }

        public Task<int> DeleteActivitiesAsync(DateTime from, DateTime to) => DeleteActivitiesAsync(a => a.StartedAt >= from && a.StartedAt < to);

        /// <summary>
        /// Deleted means gone from the inbox too: an open suggestion says in words what it was made from.
        /// It goes, and its day is worked out again from what is left. Time the user booked stays; only
        /// its link to the deleted activity goes.
        /// </summary>
        private async Task<int> DeleteActivitiesAsync(Expression<Func<ActivityEvent, bool>> which)
        {
            var userId = UserId;
            var (count, days) = await db.InUserLockAsync(userId, async () =>
            {
                var mine = db.ActivityEvents.Where(a => a.UserId == userId).Where(which);
                var gone = (await mine.Select(a => a.Id).ToListAsync()).ToHashSet();
                if (gone.Count == 0) return (0, new HashSet<DateOnly>());
                // Still in the calendar or the sent items at Microsoft: without this the next look at the day would bring it back.
                var appointments = await db.ActivityEvents
                    .Where(a => a.UserId == userId && gone.Contains(a.Id) && (a.Source == ActivitySource.Calendar || a.Source == ActivitySource.Mail) && a.ContentHash != null)
                    .Select(a => new ForgottenAppointment { UserId = userId, KeyHash = a.ContentHash!, StartedAt = a.StartedAt }).ToListAsync();
                db.ForgottenAppointments.AddRange(appointments);
                await db.ActivityEvents.Where(a => a.UserId == userId && gone.Contains(a.Id)).ExecuteDeleteAsync();

                var again = new HashSet<DateOnly>();
                foreach (var s in await db.Suggestions.Where(s => s.UserId == userId && s.ActivityEventIds.Any(i => gone.Contains(i))).ToListAsync())
                {
                    s.ActivityEventIds = s.ActivityEventIds.Where(i => !gone.Contains(i)).ToList();
                    var replaceable = s.Status == SuggestionStatus.Open && !s.EditedByUser;
                    if (replaceable) again.Add(FirmClock.LocalDate(s.StartedAt));
                    if (replaceable || (s.Status != SuggestionStatus.Accepted && s.ActivityEventIds.Count == 0)) db.Suggestions.Remove(s);
                }
                await db.SaveChangesAsync();
                return (gone.Count, again);
            });
            foreach (var day in days) await BuildMineAsync(day);
            return count;
        }

        public async Task ForgetLearnedAsync()
        {
            var userId = UserId;
            var days = await db.InUserLockAsync(userId, async () =>
            {
                await db.AttributionMemories.Where(m => m.UserId == userId).ExecuteDeleteAsync();
                // Open suggestions still say what was learned: their days are worked out again without it.
                var open = await db.Suggestions.AsNoTracking()
                    .Where(s => s.UserId == userId && s.Status == SuggestionStatus.Open && !s.EditedByUser && s.Reason.Contains(LearnedMatches.Reason))
                    .Select(s => s.StartedAt).ToListAsync();
                return open.Select(FirmClock.LocalDate).ToHashSet();
            });
            foreach (var day in days) await BuildMineAsync(day);
        }

        private Guid UserId => tenant.UserId ?? throw new InvalidOperationException("No signed-in user for this request.");

        private async Task<Suggestion> OwnOpenAsync(Guid id, Guid userId)
        {
            var suggestion = await db.Suggestions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId)
                             ?? throw DomainException.NotFound("Suggestion");
            return suggestion.Status == SuggestionStatus.Open
                ? suggestion
                : throw DomainException.Conflict("This suggestion was already accepted or rejected.");
        }

        private async Task<IReadOnlyList<SuggestionResponse>> ToResponsesAsync(IReadOnlyList<Suggestion> list)
        {
            var clientIds = list.Where(s => s.ClientId is not null).Select(s => s.ClientId!.Value).Distinct().ToList();
            var dossierIds = list.Where(s => s.DossierId is not null).Select(s => s.DossierId!.Value).Distinct().ToList();
            var activityIds = list.SelectMany(s => s.ActivityEventIds).Distinct().ToList();

            var clients = await db.Clients.AsNoTracking().Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
            var dossiers = await db.Dossiers.AsNoTracking().Include(d => d.Client).Include(d => d.ServiceType)
                .Where(d => dossierIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
            var userId = UserId;
            var activities = await db.ActivityEvents.AsNoTracking()
                .Where(a => a.UserId == userId && activityIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);

            return list.Select(s =>
            {
                var dossier = s.DossierId is { } d && dossiers.TryGetValue(d, out var found) ? found : null;
                var shown = s.ActivityEventIds
                    .Where(activities.ContainsKey).Select(id => activities[id])
                    // A message runs from its first draft; the time measured for it is what the suggestion says.
                    .Select(a => (Activity: a, Minutes: a.Source == ActivitySource.Mail ? Math.Min(s.Minutes, Overlap(a, s.StartedAt, s.EndedAt)) : Overlap(a, s.StartedAt, s.EndedAt)))
                    .GroupBy(x => (x.Activity.Source, x.Activity.App, x.Activity.Title, x.Activity.Reference))
                    .Select(g => new SuggestionActivity(g.Key.Source, g.Key.App, g.Key.Title, g.Key.Reference, (int)Math.Round(g.Sum(x => x.Minutes))))
                    .OrderByDescending(a => a.Minutes).Take(8).ToList();
                return new SuggestionResponse(
                    s.Id, s.StartedAt, s.EndedAt, s.Minutes,
                    s.ClientId, s.ClientId is { } c && clients.TryGetValue(c, out var name) ? name : null,
                    s.DossierId, dossier is null ? null : DossierService.Title(dossier),
                    s.ServiceTypeId, dossier?.ChargeBasis, s.SuggestedCharge, s.Confidence, s.Reason, s.Status, s.EditedByUser, shown);
            }).ToList();
        }

        internal static double Overlap(ActivityEvent a, DateTime from, DateTime to)
        {
            var start = a.StartedAt > from ? a.StartedAt : from;
            var end = a.EndedAt is { } e && e < to ? e : to;
            return end > start ? (end - start).TotalMinutes : 0;
        }
    }
}
