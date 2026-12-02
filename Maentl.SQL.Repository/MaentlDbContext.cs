using System.Linq.Expressions;
using Maentl.SQL.Model;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Maentl.SQL.Repository
{
    public class MaentlDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>, IDataProtectionKeyContext
    {
        private readonly ITenantProvider? _tenantProvider;

        public MaentlDbContext(DbContextOptions<MaentlDbContext> options, ITenantProvider? tenantProvider = null)
            : base(options)
        {
            _tenantProvider = tenantProvider;
        }

        /// <summary>The tenant this context reads and writes; null means "no tenant" and matches no rows.</summary>
        public Guid? CurrentTenantId => _tenantProvider?.TenantId;

        // Used by the query filters; EF Core evaluates it per context instance.
        private Guid FilterTenantId => CurrentTenantId ?? Guid.Empty;

        public DbSet<Tenant> Tenants => Set<Tenant>();
        public DbSet<WorkEntry> WorkEntries => Set<WorkEntry>();
        public DbSet<Document> Documents => Set<Document>();
        public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();
        public DbSet<EmailActivity> EmailActivities => Set<EmailActivity>();
        public DbSet<Project> Projects => Set<Project>();
        public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

        /// <summary>Tables protected by row-level security (see the IdentityAndTenancy migration).</summary>
        public static readonly string[] TenantTables =
            ["WorkEntries", "Documents", "CalendarEvents", "EmailActivities", "Projects"];

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.UseOpenIddict();

            modelBuilder.Entity<AppUser>(user =>
            {
                user.HasOne(u => u.Tenant).WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
                user.HasIndex(u => u.TenantId);
            });

            foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                         .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
            {
                var entity = modelBuilder.Entity(entityType.ClrType);
                entity.HasOne(typeof(Tenant)).WithMany().HasForeignKey(nameof(ITenantOwned.TenantId))
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(nameof(ITenantOwned.TenantId));
                entity.HasQueryFilter(BuildTenantFilter(entityType.ClrType));
            }
        }

        // e => e.TenantId == this.FilterTenantId
        private LambdaExpression BuildTenantFilter(Type clrType)
        {
            var parameter = Expression.Parameter(clrType, "e");
            var body = Expression.Equal(
                Expression.Property(parameter, nameof(ITenantOwned.TenantId)),
                Expression.Property(Expression.Constant(this), nameof(FilterTenantId)));
            return Expression.Lambda(body, parameter);
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            StampTenant();
            StampAudit();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            StampTenant();
            StampAudit();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        /// <summary>Audit columns are set here, never from client input.</summary>
        private void StampAudit()
        {
            var now = DateTime.UtcNow;
            var who = _tenantProvider?.UserEmail ?? "system";

            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.Entity is not IAuditable) continue;

                if (entry.State == EntityState.Added)
                {
                    entry.Property(nameof(IAuditable.CreatedAt)).CurrentValue = now;
                    var createdBy = entry.Property(nameof(IAuditable.CreatedBy));
                    if (_tenantProvider?.UserEmail is not null || string.IsNullOrEmpty(createdBy.CurrentValue as string))
                        createdBy.CurrentValue = who;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                    entry.Property(nameof(IAuditable.CreatedBy)).IsModified = false;
                    entry.Property(nameof(IAuditable.ModifiedAt)).CurrentValue = now;
                    entry.Property(nameof(IAuditable.ModifiedBy)).CurrentValue = who;
                }
            }
        }

        /// <summary>
        /// New and changed tenant rows always get the current tenant, whatever the caller sent.
        /// Without a tenant (seeding, maintenance) the caller must set TenantId explicitly.
        /// </summary>
        private void StampTenant()
        {
            foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;

                if (CurrentTenantId is { } tenantId && tenantId != Guid.Empty)
                {
                    entry.Entity.TenantId = tenantId;
                }
                else if (entry.Entity.TenantId == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        $"Cannot save {entry.Metadata.ClrType.Name} without a tenant.");
                }
            }
        }
    }
}
