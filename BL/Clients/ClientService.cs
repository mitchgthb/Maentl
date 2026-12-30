using DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Clients
{
    public interface IClientService
    {
        Task<IReadOnlyList<ClientResponse>> ListAsync(string? search, bool includeInactive);
        Task<ClientResponse> GetAsync(Guid id);
        Task<ClientResponse> CreateAsync(ClientRequest request);
        Task<ClientResponse> UpdateAsync(Guid id, ClientRequest request);
    }

    /// <summary>Clients of the current firm (query filters and row-level security scope every query).</summary>
    public sealed class ClientService(MaentlDbContext db) : IClientService
    {
        public async Task<IReadOnlyList<ClientResponse>> ListAsync(string? search, bool includeInactive)
        {
            var query = db.Clients.Include(c => c.Contacts).AsNoTracking();
            if (!includeInactive) query = query.Where(c => c.IsActive);
            // "1001 jansen": every word must be in the name or start the client number. Typed % and _ are literal.
            foreach (var word in (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5))
            {
                var escaped = SearchText.Fold(word).Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
                var (like, prefix) = ("%" + escaped + "%", escaped + "%");
                query = query.Where(c => EF.Functions.ILike(SearchText.Translate(c.Name, SearchText.Marked, SearchText.Plain), like, @"\") || EF.Functions.ILike(c.ClientNumber, prefix, @"\"));
            }

            var clients = await query.OrderBy(c => c.Name).Take(500).ToListAsync();
            return clients.Select(ToResponse).ToList();
        }

        public async Task<ClientResponse> GetAsync(Guid id) => ToResponse(await LoadAsync(id));

        public async Task<ClientResponse> CreateAsync(ClientRequest request)
        {
            if (await db.Clients.AnyAsync(c => c.ClientNumber == request.ClientNumber))
                throw DomainException.Conflict($"Client number {request.ClientNumber} already exists.");

            var client = new Client();
            Apply(client, request);
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            return ToResponse(client);
        }

        public async Task<ClientResponse> UpdateAsync(Guid id, ClientRequest request)
        {
            var client = await LoadAsync(id);
            if (client.ClientNumber != request.ClientNumber
                && await db.Clients.AnyAsync(c => c.ClientNumber == request.ClientNumber))
                throw DomainException.Conflict($"Client number {request.ClientNumber} already exists.");

            Apply(client, request);
            await db.SaveChangesAsync();
            return ToResponse(client);
        }

        private async Task<Client> LoadAsync(Guid id) =>
            await db.Clients.Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == id)
            ?? throw DomainException.NotFound("Client");

        private void Apply(Client client, ClientRequest request)
        {
            var (domains, problems) = ClientRules.CleanDomains(request.EmailDomains);
            if (problems.Count > 0) throw DomainException.Invalid(string.Join(" ", problems));

            client.ClientNumber = request.ClientNumber.Trim();
            client.Name = request.Name.Trim();
            client.KvkNumber = ClientRules.NormalizeKvk(request.KvkNumber);
            client.VatNumber = ClientRules.NormalizeVat(request.VatNumber);
            client.EmailDomains = domains;
            client.FolderPatterns = request.FolderPatterns
                .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct().ToList();
            client.IsActive = request.IsActive;

            // Replace the contact list with what was sent (matched by email or name to keep ids stable).
            var incoming = request.Contacts;
            var keep = new List<ClientContact>();
            foreach (var c in incoming)
            {
                var existing = client.Contacts.FirstOrDefault(x =>
                    (c.Email is not null && string.Equals(x.Email, c.Email, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase));
                existing ??= new ClientContact();
                existing.Name = c.Name.Trim();
                existing.Email = c.Email?.Trim().ToLowerInvariant();
                existing.Phone = c.Phone?.Trim();
                if (!keep.Contains(existing)) keep.Add(existing);
            }
            foreach (var removed in client.Contacts.Except(keep).ToList())
                db.ClientContacts.Remove(removed);
            client.Contacts = keep;
        }

        internal static ClientResponse ToResponse(Client c) => new(
            c.Id, c.ClientNumber, c.Name, c.KvkNumber, c.VatNumber, c.EmailDomains, c.FolderPatterns, c.IsActive,
            c.Contacts.OrderBy(x => x.Name).Select(x => new ContactResponse(x.Id, x.Name, x.Email, x.Phone)).ToList());
    }
}
