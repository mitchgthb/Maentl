using System.Globalization;
using System.Text.Json;
using BL.Access;
using BL.Suggestions;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Work
{
    public interface ITimeExportService
    {
        /// <summary>The approved time of a period as CSV. Marks it as exported, so the next file does not hold it again.</summary>
        Task<string> ExportAsync(TimeExportRequest request);

        /// <summary>Who exported what period, newest first: every partner sees what the others took out.</summary>
        Task<IReadOnlyList<TimeExportResponse>> ListAsync();
    }

    /// <summary>
    /// The file goes straight to the partner who asked; nothing is kept on the server, so there is
    /// nothing to expire or to steal later. Each export is one event in the audit log, and its entries
    /// carry the number of that event.
    /// </summary>
    public sealed class TimeExportService(MaentlDbContext db, ITenantProvider tenant, IAccessService access) : ITimeExportService
    {
        public const int MaxEntries = 50_000;

        /// <summary>Enough to correct a mistake or two, too few to empty the firm month by month unnoticed.</summary>
        public const int MaxPerHour = 10;

        public const string AuditType = "TimeExport";

        internal sealed record Details(DateOnly From, DateOnly To, bool IncludeExported, int Entries, int Minutes);

        private IQueryable<AuditEvent> Exports => db.AuditEvents.AsNoTracking().Where(a => a.EntityType == AuditType);

        public async Task<string> ExportAsync(TimeExportRequest request)
        {
            await access.RequireAsync(Permission.TimeExport);
            DateRange.Check(request.From, request.To);
            var me = CurrentUser.Id(tenant);

            // One export per firm at a time, and all or nothing: no entry ends up in two files or in none.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"time-export:" + tenant.TenantId}, 0))");

                var hourAgo = DateTime.UtcNow.AddHours(-1);
                if (await Exports.CountAsync(a => a.ActorUserId == me && a.At > hourAgo) >= MaxPerHour)
                    throw DomainException.Conflict($"You made {MaxPerHour} exports in the last hour. Try again later.");

                var id = Guid.NewGuid();
                await db.TimeEntries
                    .Where(t => t.Status == TimeEntryStatus.Approved && t.WorkDate >= request.From && t.WorkDate <= request.To)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TimeEntryStatus.Exported).SetProperty(t => t.ExportId, id));

                var entries = await db.TimeEntries.AsNoTracking()
                    .Include(t => t.Dossier).ThenInclude(d => d!.Client)
                    .Include(t => t.Dossier).ThenInclude(d => d!.ServiceType)
                    .Include(t => t.ServiceType)
                    .Where(t => t.ExportId == id || (request.IncludeExported && t.Status == TimeEntryStatus.Exported
                                                     && t.WorkDate >= request.From && t.WorkDate <= request.To))
                    .OrderBy(t => t.WorkDate).ThenBy(t => t.UserId).ThenBy(t => t.Id)
                    .Take(MaxEntries + 1).ToListAsync();
                if (entries.Count == 0)
                    throw DomainException.Invalid(request.IncludeExported
                        ? "There is no approved time in this period."
                        : "There is no approved time in this period that was not exported before.");
                if (entries.Count > MaxEntries) throw DomainException.Invalid("This is too much for one file. Choose a shorter period.");

                db.AuditEvents.Add(new AuditEvent
                {
                    TenantId = tenant.TenantId!.Value,
                    ActorUserId = me,
                    ActorEmail = tenant.UserEmail,
                    IpAddress = tenant.IpAddress,
                    Action = "Created",
                    EntityType = AuditType,
                    EntityId = id.ToString(),
                    After = JsonSerializer.Serialize(new Details(request.From, request.To, request.IncludeExported, entries.Count, entries.Sum(e => e.ActualMinutes))),
                });
                await db.SaveChangesAsync();
                var file = await WriteAsync(entries);
                await transaction.CommitAsync();
                return file;
            });
        }

        private async Task<string> WriteAsync(List<TimeEntry> entries)
        {
            var names = await db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            var csv = new Csv("date", "colleague", "client number", "client", "tax year", "service", "minutes", "hours", "billable",
                "charge basis", "amount", "description", "approved by", "approved on", "entry id");
            foreach (var e in entries)
                csv.Row(
                    Day(e.WorkDate), names.GetValueOrDefault(e.UserId), e.Dossier?.Client?.ClientNumber, e.Dossier?.Client?.Name,
                    e.Dossier?.TaxYear.ToString(CultureInfo.InvariantCulture), (e.ServiceType ?? e.Dossier?.ServiceType)?.Name,
                    e.ActualMinutes.ToString(CultureInfo.InvariantCulture), Csv.Number(e.ActualMinutes / 60m), e.IsBillable ? "yes" : "no",
                    e.ChargeBasis.ToString(), e.ChargedAmount is { } amount ? Csv.Number(amount) : null, e.Description,
                    names.GetValueOrDefault(e.ApprovedByUserId ?? Guid.Empty), e.ApprovedAt is { } at ? Day(FirmClock.LocalDate(at)) : null, e.Id.ToString());
            return csv.ToString();
        }

        private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public async Task<IReadOnlyList<TimeExportResponse>> ListAsync()
        {
            await access.RequireAsync(Permission.TimeExport);
            var events = await Exports.OrderByDescending(a => a.Id).Take(50).ToListAsync();
            var names = await db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return events.Select(a =>
            {
                var details = JsonSerializer.Deserialize<Details>(a.After!)!;
                return new TimeExportResponse(a.EntityId, a.At, names.GetValueOrDefault(a.ActorUserId ?? Guid.Empty) ?? a.ActorEmail ?? "—",
                    details.From, details.To, details.IncludeExported, details.Entries, details.Minutes);
            }).ToList();
        }
    }
}
