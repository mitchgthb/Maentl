using Enums;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Suggestions
{
    /// <summary>The rules engine with the firm's active clients, open dossiers and what this user booked before.</summary>
    public static class ClientRulesLoader
    {
        public static async Task<AttributionRules> LoadAsync(MaentlDbContext db, Guid userId)
        {
            var clients = await db.Clients.AsNoTracking().Where(c => c.IsActive)
                .Select(c => new
                {
                    c.Id, c.ClientNumber, c.Name, c.KvkNumber, c.VatNumber, c.EmailDomains, c.FolderPatterns,
                    Emails = c.Contacts.Where(k => k.Email != null).Select(k => k.Email!).ToList(),
                }).ToListAsync();
            var dossiers = await db.Dossiers.AsNoTracking()
                .Where(d => d.Status != DossierStatus.Filed && d.Status != DossierStatus.Closed)
                .Select(d => new { d.Id, d.ClientId, d.ServiceTypeId, ServiceName = d.ServiceType!.Name, d.TaxYear, d.Deadline }).ToListAsync();
            var memories = await db.AttributionMemories.AsNoTracking().Where(m => m.UserId == userId)
                .OrderByDescending(m => m.LastSeenAt).Take(50_000)
                .Select(m => new { m.KeyHash, m.ClientId, m.Count }).ToListAsync();
            var learned = new LearnedMatches(memories.GroupBy(m => m.KeyHash).ToDictionary(
                g => g.Key, g => (IReadOnlyList<(Guid, int)>)g.Select(m => (m.ClientId, m.Count)).ToList()));
            return new AttributionRules(
                clients.Select(c => new ClientFacts(c.Id, c.ClientNumber, c.Name, c.KvkNumber, c.VatNumber, c.EmailDomains, c.FolderPatterns, c.Emails)),
                dossiers.Select(d => new DossierFacts(d.Id, d.ClientId, d.ServiceTypeId, d.ServiceName, d.TaxYear, d.Deadline)),
                learned);
        }
    }
}
