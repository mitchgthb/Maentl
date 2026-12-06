using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Work
{
    public interface IServiceTypeService
    {
        Task<IReadOnlyList<ServiceTypeResponse>> ListAsync(bool includeInactive);
        Task<ServiceTypeResponse> CreateAsync(ServiceTypeRequest request);
        Task<ServiceTypeResponse> UpdateAsync(Guid id, ServiceTypeRequest request);
    }

    /// <summary>The firm's service catalogue: tasks with a standard time and a rate or fixed fee.</summary>
    public sealed class ServiceTypeService(MaentlDbContext db) : IServiceTypeService
    {
        public async Task<IReadOnlyList<ServiceTypeResponse>> ListAsync(bool includeInactive) =>
            (await db.ServiceTypes.AsNoTracking()
                .Where(s => includeInactive || s.IsActive)
                .OrderBy(s => s.Name).ToListAsync())
            .Select(ToResponse).ToList();

        public async Task<ServiceTypeResponse> CreateAsync(ServiceTypeRequest request)
        {
            await EnsureUniqueNameAsync(request.Name, null);
            var serviceType = new ServiceType();
            Apply(serviceType, request);
            db.ServiceTypes.Add(serviceType);
            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        public async Task<ServiceTypeResponse> UpdateAsync(Guid id, ServiceTypeRequest request)
        {
            var serviceType = await db.ServiceTypes.FirstOrDefaultAsync(s => s.Id == id) ?? throw DomainException.NotFound("Service type");
            await EnsureUniqueNameAsync(request.Name, id);
            Apply(serviceType, request);
            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        private async Task EnsureUniqueNameAsync(string name, Guid? self)
        {
            var trimmed = name.Trim();
            if (await db.ServiceTypes.AnyAsync(s => s.Name == trimmed && s.Id != self))
                throw DomainException.Conflict($"A service type called \"{trimmed}\" already exists.");
        }

        private static void Apply(ServiceType s, ServiceTypeRequest r)
        {
            if (!r.IsInternal && r.ChargeBasis == ChargeBasis.Standard && r.FixedFee is null && r.HourlyRate is null)
                throw DomainException.Invalid("A standard-fee service needs a fixed fee or an hourly rate.");
            if (!r.IsInternal && r.ChargeBasis == ChargeBasis.Hourly && r.HourlyRate is null)
                throw DomainException.Invalid("An hourly service needs an hourly rate.");

            s.Name = r.Name.Trim();
            s.StandardMinutes = r.StandardMinutes;
            s.IsInternal = r.IsInternal;
            // Internal categories are never charged: no basis, rate or fee to keep.
            s.ChargeBasis = r.IsInternal ? ChargeBasis.Hourly : r.ChargeBasis;
            s.HourlyRate = r.IsInternal ? null : r.HourlyRate;
            s.FixedFee = r.IsInternal ? null : r.FixedFee;
            s.IsActive = r.IsActive;
        }

        internal static ServiceTypeResponse ToResponse(ServiceType s) =>
            new(s.Id, s.Name, s.StandardMinutes, s.ChargeBasis, s.HourlyRate, s.FixedFee, s.IsInternal, s.IsActive);
    }

    public interface IDossierService
    {
        Task<IReadOnlyList<DossierResponse>> ListAsync(Guid? clientId, int? taxYear, DossierStatus? status, string? search = null);
        Task<DossierResponse> GetAsync(Guid id);
        Task<DossierResponse> CreateAsync(DossierRequest request);
        Task<DossierResponse> UpdateAsync(Guid id, DossierRequest request);
        Task<DossierResponse> SetStatusAsync(Guid id, DossierStatus status);
    }

    /// <summary>Dossiers: one client × service type × tax year.</summary>
    public sealed class DossierService(MaentlDbContext db) : IDossierService
    {
        private IQueryable<Dossier> Dossiers => db.Dossiers.Include(d => d.Client).Include(d => d.ServiceType);

        public async Task<IReadOnlyList<DossierResponse>> ListAsync(Guid? clientId, int? taxYear, DossierStatus? status, string? search = null)
        {
            var query = Dossiers.AsNoTracking();
            // "jansen ib 2025": every word must match the client's name or number, the service or the year.
            foreach (var word in Words(search))
            {
                var escaped = EscapeLike(word);
                var (like, prefix) = ("%" + escaped + "%", escaped + "%");
                var year = int.TryParse(word, out var y) ? y : (int?)null;
                query = query.Where(d =>
                    EF.Functions.ILike(d.Client!.Name, like, "\\") || EF.Functions.ILike(d.Client!.ClientNumber, prefix, "\\")
                    || EF.Functions.ILike(d.ServiceType!.Name, like, "\\") || d.TaxYear == year);
            }
            if (clientId is not null) query = query.Where(d => d.ClientId == clientId);
            if (taxYear is not null) query = query.Where(d => d.TaxYear == taxYear);
            if (status is not null) query = query.Where(d => d.Status == status);
            var list = await query.OrderBy(d => d.Deadline ?? DateOnly.MaxValue).ThenBy(d => d.Client!.Name).Take(1000).ToListAsync();
            return list.Select(ToResponse).ToList();
        }

        public async Task<DossierResponse> GetAsync(Guid id) => ToResponse(await LoadAsync(id));

        private static IEnumerable<string> Words(string? search) =>
            (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5);

        /// <summary>Typed % and _ are searched for literally.</summary>
        private static string EscapeLike(string text) => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

        public async Task<DossierResponse> CreateAsync(DossierRequest request)
        {
            await CheckReferencesAsync(request);
            await EnsureUniqueAsync(request, null);
            var dossier = new Dossier();
            Apply(dossier, request);
            db.Dossiers.Add(dossier);
            await db.SaveChangesAsync();
            return await GetAsync(dossier.Id);
        }

        public async Task<DossierResponse> UpdateAsync(Guid id, DossierRequest request)
        {
            var dossier = await LoadAsync(id);
            await CheckReferencesAsync(request);
            await EnsureUniqueAsync(request, id);
            Apply(dossier, request);
            await db.SaveChangesAsync();
            return await GetAsync(id);
        }

        public async Task<DossierResponse> SetStatusAsync(Guid id, DossierStatus status)
        {
            var dossier = await LoadAsync(id);
            dossier.Status = status;
            await db.SaveChangesAsync();
            return ToResponse(dossier);
        }

        private async Task<Dossier> LoadAsync(Guid id) =>
            await Dossiers.FirstOrDefaultAsync(d => d.Id == id) ?? throw DomainException.NotFound("Dossier");

        // References are looked up through the tenant filter: another firm's id is simply unknown.
        private async Task CheckReferencesAsync(DossierRequest r)
        {
            if (!await db.Clients.AnyAsync(c => c.Id == r.ClientId)) throw DomainException.Invalid("Unknown client.");
            var serviceType = await db.ServiceTypes.FirstOrDefaultAsync(s => s.Id == r.ServiceTypeId) ?? throw DomainException.Invalid("Unknown service type.");
            if (serviceType.IsInternal) throw DomainException.Invalid("Internal categories cannot be used for a client dossier.");
        }

        private async Task EnsureUniqueAsync(DossierRequest r, Guid? self)
        {
            if (await db.Dossiers.AnyAsync(d => d.ClientId == r.ClientId && d.ServiceTypeId == r.ServiceTypeId && d.TaxYear == r.TaxYear && d.Id != self))
                throw DomainException.Conflict("This client already has a dossier for this service and year.");
        }

        private static void Apply(Dossier d, DossierRequest r)
        {
            d.ClientId = r.ClientId;
            d.ServiceTypeId = r.ServiceTypeId;
            d.TaxYear = r.TaxYear;
            d.Deadline = r.Deadline;
            d.ChargeBasis = r.ChargeBasis;
            d.Status = r.Status;
            d.Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim();
        }

        internal static string Title(Dossier d) => $"{d.ServiceType?.Name} {d.TaxYear} — {d.Client?.Name}";

        internal static DossierResponse ToResponse(Dossier d) => new(
            d.Id, Title(d), d.ClientId, d.Client?.ClientNumber ?? "", d.Client?.Name ?? "",
            d.ServiceTypeId, d.ServiceType?.Name ?? "", d.TaxYear, d.Deadline, d.ChargeBasis, d.Status, d.Notes);
    }
}
