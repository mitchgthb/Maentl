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

            return await InUserLockAsync(userId, async () =>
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
                var timeline = Timeline.Without(Timeline.Build(activities, from, to), segment =>
                    decided.Where(s => s.ActivityEventIds.Contains(segment.Activity.Id)).Select(s => (s.StartedAt, s.EndedAt)));

                var rules = await RulesAsync(userId);
                var planned = SuggestionPlanner.Plan(timeline, rules);

                var dossierIds = planned.Where(p => p.Dossier is not null).Select(p => p.Dossier!.Id).Distinct().ToList();
                var dossiers = await db.Dossiers.Include(d => d.ServiceType).Where(d => dossierIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);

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
                    // Hourly work: time × rate. A standard fee belongs to the task, not to each stretch of time.
                    suggestion.SuggestedCharge = dossier?.ChargeBasis == ChargeBasis.Hourly ? Charge.Suggest(ChargeBasis.Hourly, p.Minutes, dossier.ServiceType) : null;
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
            return await InUserLockAsync(userId, async () =>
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
                    if (clientId is not null) await LearnAsync(userId, clientId.Value, suggestion);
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
            var parts = await InUserLockAsync(userId, async () =>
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
                if (original.SuggestedCharge is not null && original.ServiceTypeId is { } st)
                    original.SuggestedCharge = Charge.Suggest(ChargeBasis.Hourly, original.Minutes, await db.ServiceTypes.FirstOrDefaultAsync(s => s.Id == st));
                db.Suggestions.Add(rest);
                await db.SaveChangesAsync();
                return new List<Suggestion> { original, rest };
            });
            return await ToResponsesAsync(parts);
        }

        public async Task RejectAsync(Guid id)
        {
            var userId = UserId;
            await InUserLockAsync(userId, async () =>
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
            var (count, days) = await InUserLockAsync(userId, async () =>
            {
                var mine = db.ActivityEvents.Where(a => a.UserId == userId).Where(which);
                var gone = (await mine.Select(a => a.Id).ToListAsync()).ToHashSet();
                if (gone.Count == 0) return (0, new HashSet<DateOnly>());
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

        private Guid UserId => tenant.UserId ?? throw new InvalidOperationException("No signed-in user for this request.");

        private async Task<Suggestion> OwnOpenAsync(Guid id, Guid userId)
        {
            var suggestion = await db.Suggestions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId)
                             ?? throw DomainException.NotFound("Suggestion");
            return suggestion.Status == SuggestionStatus.Open
                ? suggestion
                : throw DomainException.Conflict("This suggestion was already accepted or rejected.");
        }

        /// <summary>
        /// One change to a user's inbox at a time (a rebuild and an accept must not cross), in one
        /// transaction that is retried as a whole on a dropped connection.
        /// </summary>
        private Task<T> InUserLockAsync<T>(Guid userId, Func<Task<T>> work)
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"suggestions:" + userId}, 0))");
                var result = await work();
                await transaction.CommitAsync();
                return result;
            });
        }

        /// <summary>Learn from a booking only what the user spent real time on, not a window passed on the way.</summary>
        public static readonly TimeSpan LearnFrom = TimeSpan.FromMinutes(2);

        /// <summary>
        /// Remembers, as hashes of title and address, that this work was booked to this client. Saved
        /// with the time entry. Next time the same document or page is suggested for that client.
        /// </summary>
        private async Task LearnAsync(Guid userId, Guid clientId, Suggestion suggestion)
        {
            var activities = await db.ActivityEvents.AsNoTracking()
                .Where(a => a.UserId == userId && suggestion.ActivityEventIds.Contains(a.Id)).ToListAsync();
            var keys = activities
                .Where(a => Overlap(a, suggestion.StartedAt, suggestion.EndedAt) >= LearnFrom.TotalMinutes)
                .SelectMany(LearningKeys.For).Distinct().ToList();
            if (keys.Count == 0) return;

            var known = await db.AttributionMemories
                .Where(m => m.UserId == userId && m.ClientId == clientId && keys.Contains(m.KeyHash)).ToDictionaryAsync(m => m.KeyHash);
            var now = DateTime.UtcNow;
            foreach (var key in keys)
            {
                if (known.TryGetValue(key, out var memory)) { memory.Count++; memory.LastSeenAt = now; }
                else db.AttributionMemories.Add(new AttributionMemory { UserId = userId, KeyHash = key, ClientId = clientId, Count = 1, LastSeenAt = now });
            }
        }

        private async Task<AttributionRules> RulesAsync(Guid userId)
        {
            var clients = await db.Clients.AsNoTracking().Include(c => c.Contacts).Where(c => c.IsActive).ToListAsync();
            var dossiers = await db.Dossiers.AsNoTracking().Include(d => d.ServiceType)
                .Where(d => d.Status != DossierStatus.Filed && d.Status != DossierStatus.Closed).ToListAsync();
            var memories = await db.AttributionMemories.AsNoTracking().Where(m => m.UserId == userId)
                .OrderByDescending(m => m.LastSeenAt).Take(50_000)
                .Select(m => new { m.KeyHash, m.ClientId, m.Count }).ToListAsync();
            var learned = new LearnedMatches(memories.GroupBy(m => m.KeyHash).ToDictionary(
                g => g.Key, g => (IReadOnlyList<(Guid, int)>)g.Select(m => (m.ClientId, m.Count)).ToList()));
            return new AttributionRules(
                clients.Select(c => new ClientFacts(c.Id, c.ClientNumber, c.Name, c.KvkNumber, c.VatNumber, c.EmailDomains, c.FolderPatterns,
                    c.Contacts.Where(k => k.Email is not null).Select(k => k.Email!).ToList())),
                dossiers.Select(d => new DossierFacts(d.Id, d.ClientId, d.ServiceTypeId, d.ServiceType?.Name ?? "", d.TaxYear, d.Deadline)),
                learned);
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
                    .Select(a => (Activity: a, Minutes: Overlap(a, s.StartedAt, s.EndedAt)))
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

        private static double Overlap(ActivityEvent a, DateTime from, DateTime to)
        {
            var start = a.StartedAt > from ? a.StartedAt : from;
            var end = a.EndedAt is { } e && e < to ? e : to;
            return end > start ? (end - start).TotalMinutes : 0;
        }
    }
}
