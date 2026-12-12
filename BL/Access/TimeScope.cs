using Enums;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Access
{
    public sealed record ScopePerson(Guid Id, IReadOnlyList<UserRole> Roles, bool IsActive);

    public sealed record ScopeMembership(Guid TeamId, Guid UserId, bool IsLead);

    /// <summary>
    /// Whose confirmed time someone sees, and whose they may approve. Approval goes up a level and
    /// never to yourself: a lead approves the members of their teams; a partner approves leads, other
    /// partners, and people nobody leads.
    /// </summary>
    /// <param name="WholeFirm">Sees everyone's confirmed time.</param>
    /// <param name="Visible">Who this person sees, when not the whole firm.</param>
    /// <param name="Approvable">Whose time this person may approve. Never includes the person.</param>
    public sealed record TimeScope(bool WholeFirm, IReadOnlySet<Guid> Visible, IReadOnlySet<Guid> Approvable)
    {
        public bool Sees(Guid userId) => WholeFirm || Visible.Contains(userId);

        public bool MayApprove(Guid userId) => Approvable.Contains(userId);

        public static TimeScope Resolve(Guid me, IReadOnlyCollection<ScopePerson> people, IReadOnlyCollection<ScopeMembership> memberships)
        {
            var permissions = people.ToDictionary(p => p.Id, p => RolePermissions.For(p.Roles));
            var active = people.Where(p => p.IsActive).Select(p => p.Id).ToHashSet();
            bool Can(Guid id, Permission permission) => permissions.TryGetValue(id, out var own) && own.Contains(permission);

            // Being marked as lead means nothing without a role that approves time.
            var leads = memberships.Where(m => m.IsLead && Can(m.UserId, Permission.TimeApprove)).ToList();
            var leadIds = leads.Select(m => m.UserId).ToHashSet();
            bool GoesUp(Guid id) => leadIds.Contains(id) || Can(id, Permission.FirmTime);

            var members = memberships.Where(m => !m.IsLead).ToLookup(m => m.TeamId, m => m.UserId);
            HashSet<Guid> LedBy(IEnumerable<ScopeMembership> by) => by.SelectMany(m => members[m.TeamId]).ToHashSet();

            var mine = active.Contains(me) && Can(me, Permission.TimeView) ? LedBy(leads.Where(m => m.UserId == me)) : [];
            mine.Remove(me);
            var led = LedBy(leads.Where(m => active.Contains(m.UserId)));

            var wholeFirm = active.Contains(me) && Can(me, Permission.TimeView) && Can(me, Permission.FirmTime);
            var approvable = people.Select(p => p.Id)
                .Where(id => id != me && Can(me, Permission.TimeApprove)
                             && (GoesUp(id) ? wholeFirm : mine.Contains(id) || (wholeFirm && !led.Contains(id))))
                .ToHashSet();
            return new TimeScope(wholeFirm, mine, approvable);
        }
    }

    public interface ITimeScopeService
    {
        /// <summary>The signed-in user's scope, as teams and roles are in the database right now.</summary>
        Task<TimeScope> GetAsync();

        /// <summary>Who sees the signed-in user's confirmed time, and whether they approve it.</summary>
        Task<IReadOnlyDictionary<Guid, bool>> GetViewersAsync();
    }

    /// <summary>Read once per request, like the permissions: a team change counts from the next request.</summary>
    public sealed class TimeScopeService(MaentlDbContext db, ITenantProvider tenant) : ITimeScopeService
    {
        private Guid? _loadedFor;
        private TimeScope? _scope;

        public async Task<TimeScope> GetAsync()
        {
            if (tenant.UserId is not { } me || tenant.TenantId is not { } tenantId)
                throw new InvalidOperationException("No signed-in user for this request.");
            if (_scope is not null && _loadedFor == me) return _scope;

            var (people, memberships) = await LoadAsync(tenantId);
            _scope = TimeScope.Resolve(me, people, memberships);
            _loadedFor = me;
            return _scope;
        }

        public async Task<IReadOnlyDictionary<Guid, bool>> GetViewersAsync()
        {
            if (tenant.UserId is not { } me || tenant.TenantId is not { } tenantId)
                throw new InvalidOperationException("No signed-in user for this request.");
            var (people, memberships) = await LoadAsync(tenantId);
            return people.Where(p => p.Id != me && p.IsActive)
                .Select(p => (p.Id, Scope: TimeScope.Resolve(p.Id, people, memberships)))
                .Where(p => p.Scope.Sees(me))
                .ToDictionary(p => p.Id, p => p.Scope.MayApprove(me));
        }

        private async Task<(List<ScopePerson>, List<ScopeMembership>)> LoadAsync(Guid tenantId) => (
            await db.Users.AsNoTracking().Where(u => u.TenantId == tenantId)
                .Select(u => new ScopePerson(u.Id, u.Roles, u.IsActive)).ToListAsync(),
            await db.TeamMembers.AsNoTracking()
                .Select(m => new ScopeMembership(m.TeamId, m.UserId, m.IsLead)).ToListAsync());
    }
}
