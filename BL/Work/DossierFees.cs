using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Work
{
    /// <summary>What confirmed time already used of the standard fee of one service on one dossier.</summary>
    /// <param name="FeeCharged">An entry carries the fee.</param>
    /// <param name="Minutes">The time so far: it counts against what the fee covers.</param>
    public readonly record struct FeeState(bool FeeCharged, int Minutes)
    {
        public FeeState With(int minutes) => new(true, Minutes + minutes);
    }

    /// <summary>
    /// Keeps track of the standard fee per dossier, for services that charge it once per dossier. The rows are kept
    /// for every service, so the setting is right from the moment it is switched on. They say nothing about who worked:
    /// people cannot see each other's time, and need to know only that the fee was charged.
    /// Nothing is saved here; the caller saves it with the time entry.
    /// </summary>
    public static class DossierFees
    {
        public static bool Uses(ChargeBasis basis) => basis is ChargeBasis.Standard or ChargeBasis.AtLeastStandard or ChargeBasis.StandardPlusExtra;

        private static bool Counts(TimeEntry entry) => entry is { IsBillable: true, DossierId: not null, ServiceTypeId: not null } && Uses(entry.ChargeBasis);

        /// <summary>One change to a dossier's fee at a time, until the transaction ends: two people confirming together must not both get it.</summary>
        public static async Task LockAsync(MaentlDbContext db, Guid? dossierId)
        {
            if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("The fee of a dossier is locked inside a transaction.");
            if (dossierId is { } id)
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"dossier-fee:" + id}, 0))");
        }

        /// <summary>By dossier and service, only for services that charge the fee once.</summary>
        public static async Task<Dictionary<(Guid Dossier, Guid Service), FeeState>> LoadAsync(MaentlDbContext db, IEnumerable<Guid> dossiers, Guid? except = null)
        {
            var ids = dossiers.Distinct().ToList();
            if (ids.Count == 0) return [];
            var used = await db.FeeUses.AsNoTracking().Where(f => ids.Contains(f.DossierId) && f.TimeEntryId != except)
                .GroupBy(f => new { f.DossierId, f.ServiceTypeId })
                .Select(g => new { g.Key, Fees = g.Count(f => f.HasFee), Minutes = g.Sum(f => f.Minutes) }).ToListAsync();
            var services = used.Select(u => u.Key.ServiceTypeId).Distinct().ToList();
            var once = await db.ServiceTypes.Where(s => services.Contains(s.Id) && s.FeeOncePerDossier).Select(s => s.Id).ToListAsync();
            return used.Where(u => once.Contains(u.Key.ServiceTypeId))
                .ToDictionary(u => (u.Key.DossierId, u.Key.ServiceTypeId), u => new FeeState(u.Fees > 0, u.Minutes));
        }

        public static FeeState Of(this Dictionary<(Guid, Guid), FeeState> states, TimeEntry entry) =>
            Counts(entry) ? states.GetValueOrDefault((entry.DossierId!.Value, entry.ServiceTypeId!.Value)) : default;

        /// <summary>The entry is final now: write down what it used.</summary>
        public static void Record(MaentlDbContext db, TimeEntry entry, FeeState before)
        {
            if (Counts(entry) && entry.ChargedAmount is not null)
                db.FeeUses.Add(new FeeUse
                {
                    TimeEntryId = entry.Id, DossierId = entry.DossierId!.Value, ServiceTypeId = entry.ServiceTypeId!.Value,
                    Minutes = entry.ActualMinutes, HasFee = !before.FeeCharged,
                });
        }

        /// <summary>A returned entry is changed: what it used is free again, and the next confirmed entry gets the fee.</summary>
        public static async Task ReleaseAsync(MaentlDbContext db, TimeEntry entry)
        {
            await LockAsync(db, entry.DossierId);
            db.FeeUses.RemoveRange(await db.FeeUses.Where(f => f.TimeEntryId == entry.Id).ToListAsync());
        }
    }
}
