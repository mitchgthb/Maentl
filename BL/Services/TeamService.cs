using BL.Access;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Services
{
    public interface ITeamService
    {
        Task<IReadOnlyList<TeamResponse>> ListAsync();
        Task<TeamResponse> CreateAsync(TeamRequest request);
        /// <summary>Replaces the name and the whole member list.</summary>
        Task<TeamResponse> UpdateAsync(Guid id, TeamRequest request);
        Task DeleteAsync(Guid id);
    }

    /// <summary>
    /// Teams decide whose time a lead sees and approves, so nobody changes a team they are in
    /// themselves: otherwise an admin who also leads a team could add people to see their time.
    /// Every change is in the audit log, per member.
    /// </summary>
    public sealed class TeamService(MaentlDbContext db, ITenantProvider tenant, IAccessService access) : ITeamService
    {
        private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No tenant for this request.");

        public async Task<IReadOnlyList<TeamResponse>> ListAsync()
        {
            await access.RequireAsync(Permission.UsersManage);
            var teams = await db.Teams.AsNoTracking().Include(t => t.Members).OrderBy(t => t.Name).ToListAsync();
            var people = await PeopleAsync();
            return teams.Select(t => ToResponse(t, people)).ToList();
        }

        public async Task<TeamResponse> CreateAsync(TeamRequest request)
        {
            await access.RequireAsync(Permission.UsersManage);
            var team = new Team { Id = Guid.NewGuid() };
            var people = await ApplyAsync(team, request);
            db.Teams.Add(team);
            await db.SaveChangesAsync();
            return ToResponse(team, people);
        }

        public async Task<TeamResponse> UpdateAsync(Guid id, TeamRequest request)
        {
            await access.RequireAsync(Permission.UsersManage);
            var team = await LoadAsync(id);
            var people = await ApplyAsync(team, request);
            await db.SaveChangesAsync();
            return ToResponse(team, people);
        }

        public async Task DeleteAsync(Guid id)
        {
            await access.RequireAsync(Permission.UsersManage);
            var team = await LoadAsync(id);
            RefuseOwnTeam(team.Members.Select(m => m.UserId));
            db.TeamMembers.RemoveRange(team.Members); // one by one, so the audit log names each member
            db.Teams.Remove(team);
            await db.SaveChangesAsync();
        }

        private async Task<Team> LoadAsync(Guid id) =>
            await db.Teams.Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == id) ?? throw DomainException.NotFound("Team");

        private void RefuseOwnTeam(IEnumerable<Guid> memberIds)
        {
            if (memberIds.Contains(CurrentUserId))
                throw DomainException.Forbidden("You cannot change a team you are in yourself. Ask another admin.");
        }

        private Guid CurrentUserId => tenant.UserId ?? throw new InvalidOperationException("No signed-in user for this request.");

        private async Task<Dictionary<Guid, AppUser>> PeopleAsync() =>
            await db.Users.AsNoTracking().Where(u => u.TenantId == TenantId).ToDictionaryAsync(u => u.Id);

        private async Task<Dictionary<Guid, AppUser>> ApplyAsync(Team team, TeamRequest request)
        {
            var wanted = request.Members;
            RefuseOwnTeam(team.Members.Select(m => m.UserId).Concat(wanted.Select(m => m.UserId)));
            if (wanted.DistinctBy(m => m.UserId).Count() != wanted.Count)
                throw DomainException.Invalid("Each person can be in a team only once.");

            var name = request.Name.Trim();
            if (await db.Teams.AnyAsync(t => t.Name == name && t.Id != team.Id))
                throw DomainException.Conflict($"A team called \"{name}\" already exists.");

            var people = await PeopleAsync();
            var current = team.Members.ToDictionary(m => m.UserId);
            foreach (var member in wanted)
            {
                // Someone who left may stay in the list, but cannot be added.
                if (!people.TryGetValue(member.UserId, out var person) || (!person.IsActive && !current.ContainsKey(member.UserId)))
                    throw DomainException.Invalid("Unknown colleague.");
                if (member.IsLead && !RolePermissions.For(person.Roles).Contains(Permission.TimeApprove))
                    throw DomainException.Invalid($"{person.DisplayName} needs the team lead or partner role to lead a team.");
            }

            team.Name = name;
            foreach (var gone in team.Members.Where(m => wanted.All(w => w.UserId != m.UserId)).ToList())
            {
                team.Members.Remove(gone);
                db.TeamMembers.Remove(gone);
            }
            foreach (var member in wanted)
            {
                if (current.TryGetValue(member.UserId, out var existing)) existing.IsLead = member.IsLead;
                else
                {
                    var added = new TeamMember { TeamId = team.Id, UserId = member.UserId, IsLead = member.IsLead };
                    team.Members.Add(added);
                    db.TeamMembers.Add(added);
                }
            }
            return people;
        }

        private static TeamResponse ToResponse(Team team, Dictionary<Guid, AppUser> people) => new(
            team.Id, team.Name,
            team.Members.Select(m => new TeamMemberResponse(m.UserId, people[m.UserId].DisplayName, m.IsLead, people[m.UserId].IsActive))
                .OrderByDescending(m => m.IsLead).ThenBy(m => m.DisplayName).ToList());
    }
}
