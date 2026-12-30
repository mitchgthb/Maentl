using System.Linq.Expressions;
using System.Text.Json;
using Maentl.SQL.Model;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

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

        /// <summary>The person this context works for; null means nobody, and no personal rows.</summary>
        public Guid? CurrentUserId => _tenantProvider?.UserId;

        // Used by the query filters; EF Core evaluates it per context instance.
        private Guid FilterTenantId => CurrentTenantId ?? Guid.Empty;

        public DbSet<Tenant> Tenants => Set<Tenant>();
        public DbSet<Client> Clients => Set<Client>();
        public DbSet<ClientContact> ClientContacts => Set<ClientContact>();
        public DbSet<ServiceType> ServiceTypes => Set<ServiceType>();
        public DbSet<ServicePrice> ServicePrices => Set<ServicePrice>();
        public DbSet<Dossier> Dossiers => Set<Dossier>();
        public DbSet<ActivityEvent> ActivityEvents => Set<ActivityEvent>();
        public DbSet<Suggestion> Suggestions => Set<Suggestion>();
        public DbSet<CapturePause> CapturePauses => Set<CapturePause>();
        public DbSet<AttributionMemory> AttributionMemories => Set<AttributionMemory>();
        public DbSet<MicrosoftDirectory> MicrosoftDirectories => Set<MicrosoftDirectory>();
        public DbSet<MicrosoftConnection> MicrosoftConnections => Set<MicrosoftConnection>();
        public DbSet<ForgottenAppointment> ForgottenAppointments => Set<ForgottenAppointment>();
        public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
        public DbSet<FeeUse> FeeUses => Set<FeeUse>();
        public DbSet<ReportWeek> ReportWeeks => Set<ReportWeek>();
        public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
        public DbSet<Device> Devices => Set<Device>();
        public DbSet<Team> Teams => Set<Team>();
        public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
        public DbSet<DeviceEnrolmentCode> DeviceEnrolmentCodes => Set<DeviceEnrolmentCode>();
        public DbSet<UserSession> UserSessions => Set<UserSession>();
        public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

        /// <summary>
        /// Tables whose rows only their owner can read or change, whatever the query: row-level security
        /// compares UserId with the signed-in user. No role and no background job is exempt.
        /// </summary>
        public static readonly string[] PersonalTables = ["ActivityEvents", "Suggestions", "AttributionMemories", "CapturePauses", "MicrosoftConnections", "ForgottenAppointments"];

        /// <summary>Tables protected by row-level security. A new tenant table must be added here and get a policy in its migration.</summary>
        public static readonly string[] TenantTables =
        [
            "Clients", "ClientContacts", "ServiceTypes", "ServicePrices", "Dossiers",
            "ActivityEvents", "Suggestions", "TimeEntries", "FeeUses", "ReportWeeks", "AuditEvents", "Devices", "AttributionMemories", "CapturePauses",
            "MicrosoftDirectories", "MicrosoftConnections", "ForgottenAppointments", "Teams", "TeamMembers",
        ];

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.UseOpenIddict();

            modelBuilder.Entity<AppUser>(user =>
            {
                user.HasOne(u => u.Tenant).WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
                user.HasIndex(u => u.TenantId);
                // Identity saves the whole user each time; an older copy must not bring back a used code.
                user.Property(u => u.LastCodeStep).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
                user.Property(u => u.LastSignInOn).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
                user.HasAlternateKey(u => new { u.TenantId, u.Id });
            });

            foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                         .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
            {
                var entity = modelBuilder.Entity(entityType.ClrType);
                entity.HasOne(typeof(Tenant)).WithMany().HasForeignKey(nameof(ITenantOwned.TenantId))
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasQueryFilter(BuildTenantFilter(entityType.ClrType));
            }

            // Every reference between tenant tables is a composite (TenantId, Id) foreign key,
            // so the database itself refuses a link to another firm's row. (Foreign-key checks
            // bypass row-level security, so the TenantId in the key is what stops it.)
            modelBuilder.Entity<Client>(e =>
            {
                e.HasAlternateKey(c => new { c.TenantId, c.Id });
                e.HasIndex(c => new { c.TenantId, c.ClientNumber }).IsUnique();
                e.Property<string>(SearchText.Column).HasComputedColumnSql(SearchText.ColumnSql, stored: true);
                e.HasMany(c => c.Contacts).WithOne()
                    .HasForeignKey(cc => new { cc.TenantId, cc.ClientId })
                    .HasPrincipalKey(c => new { c.TenantId, c.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ServiceType>(e =>
            {
                e.HasAlternateKey(s => new { s.TenantId, s.Id });
                e.HasIndex(s => new { s.TenantId, s.Name }).IsUnique();
                e.Property<string>(SearchText.Column).HasComputedColumnSql(SearchText.ColumnSql, stored: true);
                e.HasMany(s => s.Prices).WithOne()
                    .HasForeignKey(p => new { p.TenantId, p.ServiceTypeId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ServicePrice>(e =>
            {
                e.HasIndex(p => new { p.TenantId, p.ServiceTypeId, p.ValidFrom }).IsUnique();
                e.Property(p => p.HourlyRate).HasPrecision(12, 2);
                e.Property(p => p.FixedFee).HasPrecision(12, 2);
            });

            modelBuilder.Entity<Dossier>(e =>
            {
                e.HasAlternateKey(d => new { d.TenantId, d.Id });
                e.HasIndex(d => new { d.TenantId, d.ClientId, d.ServiceTypeId, d.TaxYear }).IsUnique();
                e.HasOne(d => d.Client).WithMany()
                    .HasForeignKey(d => new { d.TenantId, d.ClientId })
                    .HasPrincipalKey(c => new { c.TenantId, c.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne(d => d.ServiceType).WithMany()
                    .HasForeignKey(d => new { d.TenantId, d.ServiceTypeId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ActivityEvent>(e =>
            {
                e.HasIndex(a => new { a.TenantId, a.UserId, a.StartedAt });
                e.HasIndex(a => new { a.TenantId, a.StartedAt }); // retention: delete by age per firm
                e.HasIndex(a => new { a.TenantId, a.UserId, a.ContentHash }).IsUnique().HasFilter("\"ContentHash\" IS NOT NULL");
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(a => new { a.TenantId, a.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Suggestion>(e =>
            {
                e.HasIndex(s => new { s.TenantId, s.UserId, s.Status });
                e.HasIndex(s => new { s.TenantId, s.UserId, s.StartedAt }); // the inbox: one user's day
                e.Property(s => s.SuggestedCharge).HasPrecision(12, 2);
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(s => new { s.TenantId, s.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Client>().WithMany()
                    .HasForeignKey(s => new { s.TenantId, s.ClientId })
                    .HasPrincipalKey(c => new { c.TenantId, c.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<Dossier>().WithMany()
                    .HasForeignKey(s => new { s.TenantId, s.DossierId })
                    .HasPrincipalKey(d => new { d.TenantId, d.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<ServiceType>().WithMany()
                    .HasForeignKey(s => new { s.TenantId, s.ServiceTypeId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<CapturePause>(e =>
            {
                e.HasIndex(p => new { p.TenantId, p.UserId, p.StartedAt });
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(p => new { p.TenantId, p.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MicrosoftDirectory>(e =>
            {
                e.HasKey(d => d.TenantId);
                e.HasAlternateKey(d => new { d.TenantId, d.DirectoryId });
            });

            modelBuilder.Entity<MicrosoftConnection>(e =>
            {
                e.HasIndex(c => new { c.TenantId, c.UserId }).IsUnique();
                e.HasIndex(c => new { c.TenantId, c.MicrosoftUserId }).IsUnique(); // one account, one person
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(c => new { c.TenantId, c.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
                // Withdrawing for the firm is deleting its row: the database deletes these with it.
                e.HasOne<MicrosoftDirectory>().WithMany()
                    .HasForeignKey(c => new { c.TenantId, c.DirectoryId })
                    .HasPrincipalKey(d => new { d.TenantId, d.DirectoryId })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ForgottenAppointment>(e =>
            {
                e.HasIndex(f => new { f.TenantId, f.UserId, f.KeyHash }).IsUnique();
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(f => new { f.TenantId, f.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AttributionMemory>(e =>
            {
                e.HasIndex(m => new { m.TenantId, m.UserId, m.KeyHash, m.ClientId }).IsUnique();
                e.HasIndex(m => new { m.TenantId, m.LastSeenAt }); // retention
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(m => new { m.TenantId, m.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Client>().WithMany()
                    .HasForeignKey(m => new { m.TenantId, m.ClientId })
                    .HasPrincipalKey(c => new { c.TenantId, c.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<TimeEntry>(e =>
            {
                e.HasIndex(t => new { t.TenantId, t.UserId, t.WorkDate });
                // A suggestion becomes at most one time entry, even when accepted twice at the same moment.
                e.HasIndex(t => new { t.TenantId, t.SuggestionId }).IsUnique().HasFilter("\"SuggestionId\" IS NOT NULL");
                e.Property(t => t.ChargedAmount).HasPrecision(12, 2);
                e.HasIndex(t => new { t.TenantId, t.Status, t.WorkDate });
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.ReturnedByUserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne(t => t.Dossier).WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.DossierId })
                    .HasPrincipalKey(d => new { d.TenantId, d.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne(t => t.ServiceType).WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.ServiceTypeId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<Suggestion>().WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.SuggestionId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(t => new { t.TenantId, t.ApprovedByUserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Restrict);
            });
            modelBuilder.Entity<TimeEntry>().HasAlternateKey(t => new { t.TenantId, t.Id });

            modelBuilder.Entity<FeeUse>(e =>
            {
                e.HasKey(f => new { f.TenantId, f.TimeEntryId });
                e.HasIndex(f => new { f.TenantId, f.DossierId, f.ServiceTypeId });
                e.HasOne<TimeEntry>().WithMany()
                    .HasForeignKey(f => new { f.TenantId, f.TimeEntryId })
                    .HasPrincipalKey(t => new { t.TenantId, t.Id })
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Dossier>().WithMany()
                    .HasForeignKey(f => new { f.TenantId, f.DossierId })
                    .HasPrincipalKey(d => new { d.TenantId, d.Id })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<ServiceType>().WithMany()
                    .HasForeignKey(f => new { f.TenantId, f.ServiceTypeId })
                    .HasPrincipalKey(s => new { s.TenantId, s.Id })
                    .OnDelete(DeleteBehavior.Restrict);
            });
            modelBuilder.Entity<ReportWeek>().HasKey(w => new { w.TenantId, w.Monday, w.Source });
            modelBuilder.Entity<Suggestion>().HasAlternateKey(s => new { s.TenantId, s.Id });

            modelBuilder.Entity<Device>(e =>
            {
                e.HasIndex(d => new { d.TenantId, d.UserId });
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(d => new { d.TenantId, d.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Team>(e =>
            {
                e.HasAlternateKey(t => new { t.TenantId, t.Id });
                e.HasIndex(t => new { t.TenantId, t.Name }).IsUnique();
                e.HasMany(t => t.Members).WithOne()
                    .HasForeignKey(m => new { m.TenantId, m.TeamId })
                    .HasPrincipalKey(t => new { t.TenantId, t.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<TeamMember>(e =>
            {
                e.HasIndex(m => new { m.TenantId, m.TeamId, m.UserId }).IsUnique();
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(m => new { m.TenantId, m.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<DeviceEnrolmentCode>(e =>
            {
                e.HasKey(c => c.CodeHash);
                e.HasIndex(c => c.ExpiresAt);
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(c => new { c.TenantId, c.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // Passkeys, mapped as Identity's schema version 3 does. Done here and not with the version
            // setting, which only a context inside the API sees: migrations and tests need the same model.
            modelBuilder.Entity<IdentityUserPasskey<Guid>>(e =>
            {
                e.ToTable("AspNetUserPasskeys");
                e.HasKey(p => p.CredentialId);
                e.Property(p => p.CredentialId).HasMaxLength(1024);
                e.OwnsOne(p => p.Data).ToJson();
                e.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<UserSession>(e =>
            {
                e.HasIndex(s => s.ExpiresAt);
                e.HasOne<AppUser>().WithMany()
                    .HasForeignKey(s => new { s.TenantId, s.UserId })
                    .HasPrincipalKey(u => new { u.TenantId, u.Id })
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AuditEvent>(e =>
            {
                // Filled in by the audit_events_chain trigger; the defaults only tell EF Core to leave them out.
                e.Property(a => a.Seq).HasDefaultValueSql("0").Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
                e.Property(a => a.Hash).HasDefaultValueSql("''").Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
                e.HasIndex(a => new { a.TenantId, a.Seq }).IsUnique();
                e.Property(a => a.Before).HasColumnType("jsonb");
                e.Property(a => a.After).HasColumnType("jsonb");
                e.HasIndex(a => new { a.TenantId, a.At });
                e.HasIndex(a => new { a.TenantId, a.EntityType, a.EntityId });
            });

            ValueChecks.Apply(modelBuilder);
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
            PrepareForSave();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            PrepareForSave();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void PrepareForSave()
        {
            StampTenant();
            StampAuditColumns();
            WriteAuditLog();
        }

        /// <summary>Audit columns are set here, never from client input.</summary>
        private void StampAuditColumns()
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

        private static readonly HashSet<string> NotAudited =
        [
            nameof(IAuditable.CreatedAt), nameof(IAuditable.CreatedBy),
            nameof(IAuditable.ModifiedAt), nameof(IAuditable.ModifiedBy),
            nameof(ITenantOwned.TenantId),
            nameof(Device.SecretHash), // never in the audit log
            nameof(MicrosoftConnection.Tokens), // never in the audit log, encrypted or not
            nameof(Device.LastSeenAt), // a heartbeat, not a change
            SearchText.Column, // the name once more
        ];

        /// <summary>One append-only AuditEvent per created, changed or deleted audited row, in the same transaction.</summary>
        private void WriteAuditLog()
        {
            var events = new List<AuditEvent>();
            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.Entity is not (IAuditLogged and ITenantOwned owned)) continue;
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;

                var properties = entry.Properties.Where(p => !NotAudited.Contains(p.Metadata.Name)).ToList();
                if (entry.State == EntityState.Modified)
                {
                    properties = properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)).ToList();
                    if (properties.Count == 0) continue;
                }

                events.Add(new AuditEvent
                {
                    TenantId = owned.TenantId,
                    At = DateTime.UtcNow,
                    ActorUserId = _tenantProvider?.UserId,
                    ActorEmail = _tenantProvider?.UserEmail ?? "system",
                    IpAddress = _tenantProvider?.IpAddress,
                    Action = entry.State switch
                    {
                        EntityState.Added => "Created",
                        EntityState.Deleted => "Deleted",
                        _ => "Updated",
                    },
                    EntityType = entry.Metadata.ClrType.Name,
                    EntityId = string.Join(",", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue)),
                    Before = entry.State == EntityState.Added ? null : ToJson(properties, original: true),
                    After = entry.State == EntityState.Deleted ? null : ToJson(properties, original: false),
                });
            }
            AuditEvents.AddRange(events);
        }

        private static string ToJson(IEnumerable<PropertyEntry> properties, bool original) =>
            JsonSerializer.Serialize(properties.ToDictionary(
                p => p.Metadata.Name,
                p => original ? p.OriginalValue : p.CurrentValue));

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
                    if (entry.State == EntityState.Modified && entry.Property(e => e.TenantId).OriginalValue != tenantId)
                        throw new InvalidOperationException("Cannot change a row of another tenant.");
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
