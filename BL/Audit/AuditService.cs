using System.Globalization;
using System.Text;
using System.Text.Json;
using BL.Access;
using BL.Suggestions;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Audit
{
    public interface IAuditService
    {
        /// <summary>Newest first. For the next page: the events before the last one of this page.</summary>
        Task<IReadOnlyList<AuditEventResponse>> ListAsync(AuditFilter filter, long? before, int take);

        /// <summary>The events as CSV for Excel, oldest first. The export itself goes in the log.</summary>
        Task<string> ExportAsync(AuditFilter filter);
    }

    /// <summary>
    /// The log holds the full content of changed rows, people's time included. Who may not see
    /// the whole firm's time (a firm admin who is not also a partner) sees that an entry changed, by whom and when, not what is in it.
    /// </summary>
    public sealed class AuditService(MaentlDbContext db, IAccessService access, ITenantProvider tenant) : IAuditService
    {
        public const int MaxExport = 50_000;

        private static readonly HashSet<string> TimeEntities = [nameof(TimeEntry)];

        public async Task<IReadOnlyList<AuditEventResponse>> ListAsync(AuditFilter filter, long? before, int take)
        {
            var seesTime = await RequireAsync();
            var query = Filtered(filter);
            if (before is not null) query = query.Where(a => a.Id < before);
            return (await query.OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync())
                .Select(a => ToResponse(a, seesTime)).ToList();
        }

        public async Task<string> ExportAsync(AuditFilter filter)
        {
            var seesTime = await RequireAsync();
            if (filter is not { From: { } from, To: { } to }) throw DomainException.Invalid("Choose the first and the last day to export.");
            var events = await Filtered(filter).OrderBy(a => a.Id).Take(MaxExport + 1).ToListAsync();
            if (events.Count > MaxExport) throw DomainException.Invalid("This is too much for one file. Choose a shorter period.");

            db.AuditEvents.Add(new AuditEvent
            {
                TenantId = tenant.TenantId!.Value,
                ActorUserId = tenant.UserId,
                ActorEmail = tenant.UserEmail,
                IpAddress = tenant.IpAddress,
                Action = "Created",
                EntityType = "AuditExport",
                EntityId = Guid.NewGuid().ToString(),
                After = JsonSerializer.Serialize(new { From = from, To = to, filter.EntityType, filter.ActorId, filter.EntityId, Events = events.Count }),
            });
            await db.SaveChangesAsync();

            var csv = new StringBuilder("nr;when;who;action;record;record id;before;after;ip address;hash\r\n");
            foreach (var e in events)
            {
                var row = ToResponse(e, seesTime);
                csv.AppendJoin(';', new[]
                {
                    e.Seq.ToString(CultureInfo.InvariantCulture),
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(e.At, DateTimeKind.Utc), FirmClock.Zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    row.ActorEmail, row.Action, row.EntityType, row.EntityId,
                    row.DetailsHidden ? "(hidden: someone's time)" : row.Before, row.After, row.IpAddress, e.Hash,
                }.Select(Cell)).Append("\r\n");
            }
            return csv.ToString();
        }

        /// <summary>One CSV cell. A value Excel would take for a formula gets an apostrophe in front, so it stays text.</summary>
        public static string Cell(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if ("=+-@\t\r".Contains(value[0])) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>Returns whether the reader may also see what is in people's time.</summary>
        private async Task<bool> RequireAsync()
        {
            await access.RequireAsync(Permission.AuditView);
            return await access.CanAsync(Permission.TimeView) && await access.CanAsync(Permission.FirmTime);
        }

        private IQueryable<AuditEvent> Filtered(AuditFilter filter)
        {
            if ((filter.From ?? filter.To) is { } first) DateRange.Check(first, filter.To ?? first);
            var query = db.AuditEvents.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(filter.EntityType)) query = query.Where(a => a.EntityType == filter.EntityType);
            if (!string.IsNullOrWhiteSpace(filter.EntityId)) query = query.Where(a => a.EntityId == filter.EntityId);
            if (filter.ActorId is { } actor) query = query.Where(a => a.ActorUserId == actor);
            if (filter.From is { } from)
            {
                var start = FirmClock.Day(from).From;
                query = query.Where(a => a.At >= start);
            }
            if (filter.To is { } to)
            {
                var end = FirmClock.Day(to).To;
                query = query.Where(a => a.At < end);
            }
            return query;
        }

        private static AuditEventResponse ToResponse(AuditEvent a, bool seesTime)
        {
            var hidden = !seesTime && TimeEntities.Contains(a.EntityType);
            return new AuditEventResponse(a.Id, a.At, a.ActorEmail, a.Action, a.EntityType, a.EntityId,
                hidden ? null : a.Before, hidden ? null : a.After, a.IpAddress, hidden);
        }
    }
}
