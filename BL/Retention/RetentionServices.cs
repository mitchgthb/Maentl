using System.Text.Json;
using System.Text.RegularExpressions;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Retention
{
    public interface IFirmSettingsService
    {
        Task<FirmSettingsResponse> GetAsync();
        Task<FirmSettingsResponse> UpdateAsync(FirmSettingsRequest request);
    }

    /// <summary>The signed-in user's own firm. Everyone may read the settings; only firm admins change them.</summary>
    public sealed partial class FirmSettingsService(MaentlDbContext db, ITenantProvider tenant) : IFirmSettingsService
    {
        public async Task<FirmSettingsResponse> GetAsync() => ToResponse(await LoadAsync());

        public async Task<FirmSettingsResponse> UpdateAsync(FirmSettingsRequest request)
        {
            var firm = await LoadAsync();
            var before = new Dictionary<string, object>();
            var after = new Dictionary<string, object>();

            if (request.ActivityRetentionDays is { } days && days != firm.ActivityRetentionDays)
            {
                before[nameof(firm.ActivityRetentionDays)] = firm.ActivityRetentionDays;
                after[nameof(firm.ActivityRetentionDays)] = days;
                firm.ActivityRetentionDays = days;
            }

            if (request.BrowserDomains is { } list)
            {
                var domains = NormalizeDomains(list);
                if (!domains.SequenceEqual(firm.BrowserDomains))
                {
                    before[nameof(firm.BrowserDomains)] = firm.BrowserDomains.ToList();
                    after[nameof(firm.BrowserDomains)] = domains;
                    firm.BrowserDomains = domains;
                }
            }

            if (request.ExcludedApps is { } names)
            {
                var apps = NormalizeApps(names);
                if (!apps.SequenceEqual(firm.ExcludedApps))
                {
                    before[nameof(firm.ExcludedApps)] = firm.ExcludedApps.ToList();
                    after[nameof(firm.ExcludedApps)] = apps;
                    firm.ExcludedApps = apps;
                }
            }

            if (request.ReadDocuments is { } read && read != firm.ReadDocuments)
            {
                before[nameof(firm.ReadDocuments)] = firm.ReadDocuments;
                after[nameof(firm.ReadDocuments)] = read;
                firm.ReadDocuments = read;
            }

            if (request.PartnerSelfApproval is { } selfApproval && selfApproval != firm.PartnerSelfApproval)
            {
                before[nameof(firm.PartnerSelfApproval)] = firm.PartnerSelfApproval;
                after[nameof(firm.PartnerSelfApproval)] = selfApproval;
                firm.PartnerSelfApproval = selfApproval;
            }

            if (request.PilotReport is { } report && report != firm.PilotReportFrom.HasValue)
            {
                DateOnly? start = report ? FirmClock.Today : null;
                before[nameof(firm.PilotReportFrom)] = firm.PilotReportFrom?.ToString("yyyy-MM-dd") ?? "off";
                after[nameof(firm.PilotReportFrom)] = start?.ToString("yyyy-MM-dd") ?? "off";
                firm.PilotReportFrom = start;
            }
            if (firm.PilotReportFrom is not null && firm.ActivityRetentionDays < PilotReport.MinRetentionDays)
                throw DomainException.Invalid($"The pilot report needs captured activity to be kept for at least {PilotReport.MinRetentionDays} days. Keep it longer, or switch the report off.");

            if (after.Count == 0) return ToResponse(firm);
            // Off means gone, and on starts empty. In the same transaction as the setting.
            if (after.ContainsKey(nameof(firm.PilotReportFrom)))
                db.ReportWeeks.RemoveRange(await db.ReportWeeks.ToListAsync());

            // Tenant is not a tenant-owned row, so the automatic audit log does not see it: written here.
            db.AuditEvents.Add(new AuditEvent
            {
                TenantId = firm.Id,
                ActorUserId = tenant.UserId,
                ActorEmail = tenant.UserEmail,
                IpAddress = tenant.IpAddress,
                Action = "Updated",
                EntityType = nameof(Tenant),
                EntityId = firm.Id.ToString(),
                Before = JsonSerializer.Serialize(before),
                After = JsonSerializer.Serialize(after),
            });
            await db.SaveChangesAsync();
            return ToResponse(firm);
        }

        /// <summary>
        /// "https://www.Exactonline.nl/x" and "*.exactonline.nl" both become "exactonline.nl";
        /// anything that is not a plain domain is refused. Sorted and without duplicates.
        /// </summary>
        internal static List<string> NormalizeDomains(IEnumerable<string> input)
        {
            var result = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var raw in input)
            {
                var value = (raw ?? string.Empty).Trim().ToLowerInvariant();
                if (value.Length == 0) continue;
                if (value.Contains("://")) value = value[(value.IndexOf("://", StringComparison.Ordinal) + 3)..];
                value = value.Split('/', 2)[0].Split(':', 2)[0];
                if (value.StartsWith("*.", StringComparison.Ordinal)) value = value[2..];
                if (value.StartsWith("www.", StringComparison.Ordinal)) value = value[4..];
                if (!Clients.ClientRules.DomainRegex().IsMatch(value))
                    throw DomainException.Invalid($"\"{raw}\" is not a domain (for example belastingdienst.nl).");
                result.Add(value);
            }
            if (result.Count > BrowserDefaults.MaxDomains)
                throw DomainException.Invalid($"At most {BrowserDefaults.MaxDomains} sites.");
            return [.. result];
        }

        [GeneratedRegex(Patterns.App, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex AppFormat();

        /// <summary>
        /// Process names in one spelling, sorted and without duplicates. A browser is refused: the extension
        /// would still record it, under another name. What is recorded there follows from the business sites.
        /// </summary>
        internal static List<string> NormalizeApps(IEnumerable<string> input)
        {
            var result = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var raw in input)
            {
                var name = AppNames.Normalize(raw);
                if (name.Length == 0) continue;
                if (!AppFormat().IsMatch(name) || name.Any(NoHiddenCharactersAttribute.IsHidden))
                    throw DomainException.Invalid($"\"{raw}\" is not the name of a program (for example signal).");
                if (Browsers.IsBrowser(name))
                    throw DomainException.Invalid($"\"{name}\" is a browser. What is recorded in a browser follows from the business sites.");
                result.Add(name);
            }
            return [.. result];
        }

        private async Task<Tenant> LoadAsync()
        {
            var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant.");
            return await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId) ?? throw DomainException.NotFound("Firm");
        }

        private static FirmSettingsResponse ToResponse(Tenant firm) =>
            new(firm.Name, firm.ActivityRetentionDays, RetentionLimits.MinDays, RetentionLimits.MaxDays, firm.BrowserDomains, firm.ExcludedApps, firm.PartnerSelfApproval, firm.PilotReportFrom, firm.ReadDocuments);
    }

    public sealed record RetentionResult(DateTime Cutoff, int Activities, int Suggestions, int SuggestionsUnlinked, int Memories = 0);

    public interface IActivityRetentionService
    {
        /// <summary>The oldest start time the current firm still keeps.</summary>
        Task<DateTime> CutoffAsync(DateTime now);

        /// <summary>Deletes the current firm's raw activity older than its retention period.</summary>
        Task<RetentionResult> PurgeAsync(DateTime now);
    }

    /// <summary>
    /// Deletes raw captured activity once the firm's retention period has passed, within the
    /// current tenant. Activity is readable only to the person it belongs to, also for this job: it
    /// works as each person of the firm in turn, so the database needs no exception for it.
    /// Suggestions built from it go too, unless a time entry was made from them: those stay as
    /// the record of what was suggested, without their links to the deleted activity.
    /// Confirmed time entries are business records and are never touched here.
    /// What the inbox learned from bookings (hashes only) is forgotten after a year without use.
    /// </summary>
    public sealed class ActivityRetentionService(MaentlDbContext db, ITenantProvider tenant, ITenantOverride runAs) : IActivityRetentionService
    {
        public const string Actor = "system:retention";

        /// <summary>A learned match nobody booked again for this long is forgotten.</summary>
        public static readonly TimeSpan MemoryLifetime = TimeSpan.FromDays(365);

        public async Task<DateTime> CutoffAsync(DateTime now)
        {
            var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant.");
            var days = await db.Tenants.Where(t => t.Id == tenantId).Select(t => (int?)t.ActivityRetentionDays).FirstOrDefaultAsync()
                       ?? RetentionLimits.DefaultDays;
            return now.AddDays(-Math.Clamp(days, RetentionLimits.MinDays, RetentionLimits.MaxDays));
        }

        public async Task<RetentionResult> PurgeAsync(DateTime now)
        {
            var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant.");
            var cutoff = await CutoffAsync(now);

            // Everyone, also who left: their activity must go as well.
            var people = await db.Users.AsNoTracking().Where(u => u.TenantId == tenantId).Select(u => u.Id).ToListAsync();

            var total = new RetentionResult(cutoff, 0, 0, 0);
            var failures = new List<Exception>();
            foreach (var person in people)
            {
                runAs.ActAs(tenantId, person, Actor);
                try
                {
                    var done = await PurgePersonAsync(now, cutoff);
                    total = new RetentionResult(cutoff, total.Activities + done.Activities, total.Suggestions + done.Suggestions,
                        total.SuggestionsUnlinked + done.SuggestionsUnlinked, total.Memories + done.Memories);
                }
                catch (Exception e)
                {
                    failures.Add(e); // the others still get theirs deleted on time
                }
            }
            runAs.ActAs(tenantId, null, Actor);

            if (total.Activities + total.Suggestions + total.SuggestionsUnlinked + total.Memories > 0)
            {
                // Firm totals only: not what was deleted, and not whose it was.
                db.AuditEvents.Add(new AuditEvent
                {
                    TenantId = tenantId,
                    ActorEmail = Actor,
                    Action = "Deleted",
                    EntityType = nameof(ActivityEvent),
                    EntityId = "retention",
                    After = JsonSerializer.Serialize(new { Cutoff = cutoff, total.Activities, total.Suggestions, total.SuggestionsUnlinked, total.Memories }),
                });
                await db.SaveChangesAsync();
            }
            db.ChangeTracker.Clear();
            return failures.Count == 0 ? total : throw new AggregateException("Retention failed for part of the firm.", failures);
        }

        /// <summary>One person's rows in one transaction. Row-level security limits every statement to them.</summary>
        private Task<RetentionResult> PurgePersonAsync(DateTime now, DateTime cutoff)
        {
            // Retries on connection failures re-run the whole unit, so it is one transaction inside the strategy.
            var strategy = db.Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();

                var activities = await db.ActivityEvents.Where(a => a.StartedAt < cutoff).ExecuteDeleteAsync();

                var suggestions = await db.Suggestions
                    .Where(s => s.StartedAt < cutoff && s.Status != SuggestionStatus.Accepted
                                && !db.TimeEntries.Any(t => t.SuggestionId == s.Id))
                    .ExecuteDeleteAsync();

                var unlinked = await db.Suggestions
                    .Where(s => s.StartedAt < cutoff && s.ActivityEventIds.Count > 0)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.ActivityEventIds, new List<Guid>()));

                await db.CapturePauses.Where(p => p.EndsAt != null && p.EndsAt < cutoff).ExecuteDeleteAsync();

                await db.ForgottenAppointments.Where(f => f.StartedAt < cutoff).ExecuteDeleteAsync();

                var memoryCutoff = now - MemoryLifetime;
                var memories = await db.AttributionMemories.Where(m => m.LastSeenAt < memoryCutoff).ExecuteDeleteAsync();

                await transaction.CommitAsync();
                return new RetentionResult(cutoff, activities, suggestions, unlinked, memories);
            });
        }
    }
}
