using BL.Suggestions;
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
        Task<ServiceTypeResponse> UpdateAsync(Guid id, ServiceTypeUpdateRequest request);
        /// <summary>Sets the price from this date on; a price that already starts on this date is corrected.</summary>
        Task<ServiceTypeResponse> SetPriceAsync(Guid id, DateOnly validFrom, ServicePriceRequest request);
        /// <summary>Takes back a price that has not started yet.</summary>
        Task<ServiceTypeResponse> CancelPriceAsync(Guid id, DateOnly validFrom);
    }

    /// <summary>The firm's service catalogue: tasks with a standard time and a rate or fixed fee, each price from a date on.</summary>
    public sealed class ServiceTypeService(MaentlDbContext db) : IServiceTypeService
    {
        public async Task<IReadOnlyList<ServiceTypeResponse>> ListAsync(bool includeInactive) =>
            (await db.ServiceTypes.AsNoTracking().Include(s => s.Prices)
                .Where(s => includeInactive || s.IsActive)
                .OrderBy(s => s.Name).ToListAsync())
            .Select(ToResponse).ToList();

        public async Task<ServiceTypeResponse> CreateAsync(ServiceTypeRequest request)
        {
            await EnsureUniqueNameAsync(request.Name, null);
            // Internal categories are never charged: no basis, rate or fee to keep.
            var price = new ServicePrice
            {
                StandardMinutes = request.StandardMinutes,
                HourlyRate = request.IsInternal ? null : request.HourlyRate,
                FixedFee = request.IsInternal ? null : request.FixedFee,
            };
            var serviceType = new ServiceType
            {
                Name = request.Name.Trim(),
                IsInternal = request.IsInternal,
                ChargeBasis = request.IsInternal ? ChargeBasis.Hourly : request.ChargeBasis,
                FeeOncePerDossier = !request.IsInternal && request.FeeOncePerDossier,
                IsActive = request.IsActive,
                Prices = [price],
            };
            if (!serviceType.IsInternal) Charge.RequirePrice(serviceType.ChargeBasis, price);
            db.ServiceTypes.Add(serviceType);
            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        public async Task<ServiceTypeResponse> UpdateAsync(Guid id, ServiceTypeUpdateRequest request)
        {
            var serviceType = await LoadAsync(id);
            await EnsureUniqueNameAsync(request.Name, id);
            serviceType.Name = request.Name.Trim();
            serviceType.IsActive = request.IsActive;
            serviceType.FeeOncePerDossier = !serviceType.IsInternal && request.FeeOncePerDossier;
            if (!serviceType.IsInternal && serviceType.ChargeBasis != request.ChargeBasis)
            {
                Charge.RequirePrices(request.ChargeBasis, serviceType);
                serviceType.ChargeBasis = request.ChargeBasis;
            }
            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        public async Task<ServiceTypeResponse> SetPriceAsync(Guid id, DateOnly validFrom, ServicePriceRequest request)
        {
            var serviceType = await LoadAsync(id);
            if (serviceType.IsInternal) throw DomainException.Invalid("Internal categories are never charged and have no price.");
            if (validFrom < ServicePrice.Beginning) throw DomainException.Invalid("Use a date from 2000 on.");

            var price = serviceType.Prices.FirstOrDefault(p => p.ValidFrom == validFrom);
            if (price is null)
            {
                price = new ServicePrice { ServiceTypeId = id, TenantId = serviceType.TenantId, ValidFrom = validFrom };
                db.ServicePrices.Add(price); // also joins serviceType.Prices
            }
            price.StandardMinutes = request.StandardMinutes;
            price.HourlyRate = request.HourlyRate;
            price.FixedFee = request.FixedFee;

            // Open dossiers have a charge basis of their own: without the rate it needs, their work would silently get no amount.
            var bases = await db.Dossiers
                .Where(d => d.ServiceTypeId == id && d.Status != DossierStatus.Filed && d.Status != DossierStatus.Closed)
                .Select(d => d.ChargeBasis).Distinct().ToListAsync();
            foreach (var basis in bases.Append(serviceType.ChargeBasis).Distinct()) Charge.RequirePrice(basis, price);

            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        public async Task<ServiceTypeResponse> CancelPriceAsync(Guid id, DateOnly validFrom)
        {
            var serviceType = await LoadAsync(id);
            var price = serviceType.Prices.FirstOrDefault(p => p.ValidFrom == validFrom) ?? throw DomainException.NotFound("Price");
            if (validFrom <= FirmClock.Today)
                throw DomainException.Conflict("This price has already started. Correct it, or set a new price from another date.");
            db.ServicePrices.Remove(price);
            await db.SaveChangesAsync();
            return ToResponse(serviceType);
        }

        private async Task<ServiceType> LoadAsync(Guid id) =>
            await db.ServiceTypes.Include(s => s.Prices).FirstOrDefaultAsync(s => s.Id == id) ?? throw DomainException.NotFound("Service type");

        private async Task EnsureUniqueNameAsync(string name, Guid? self)
        {
            var trimmed = name.Trim();
            if (await db.ServiceTypes.AnyAsync(s => s.Name == trimmed && s.Id != self))
                throw DomainException.Conflict($"A service type called \"{trimmed}\" already exists.");
        }

        internal static ServiceTypeResponse ToResponse(ServiceType s)
        {
            var today = Charge.PriceOn(s.Prices, FirmClock.Today);
            return new(s.Id, s.Name, today.StandardMinutes, s.ChargeBasis, today.HourlyRate, today.FixedFee, s.IsInternal, s.IsActive, s.FeeOncePerDossier,
                s.Prices.OrderBy(p => p.ValidFrom)
                    .Select(p => new ServicePriceResponse(p.Id, p.ValidFrom, p.StandardMinutes, p.HourlyRate, p.FixedFee)).ToList());
        }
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
                var escaped = EscapeLike(SearchText.Fold(word));
                var (like, prefix) = ("%" + escaped + "%", escaped + "%");
                var year = int.TryParse(word, out var y) ? y : (int?)null;
                query = query.Where(d =>
                    EF.Functions.ILike(SearchText.Translate(d.Client!.Name, SearchText.Marked, SearchText.Plain), like, "\\") || EF.Functions.ILike(d.Client!.ClientNumber, prefix, "\\")
                    || EF.Functions.ILike(SearchText.Translate(d.ServiceType!.Name, SearchText.Marked, SearchText.Plain), like, "\\") || d.TaxYear == year);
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
            var serviceType = await db.ServiceTypes.AsNoTracking().Include(s => s.Prices).FirstOrDefaultAsync(s => s.Id == r.ServiceTypeId)
                              ?? throw DomainException.Invalid("Unknown service type.");
            if (serviceType.IsInternal) throw DomainException.Invalid("Internal categories cannot be used for a client dossier.");
            Charge.RequirePrices(r.ChargeBasis, serviceType);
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
