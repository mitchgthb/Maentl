using DTO;
using Maentl.SQL.Model;

namespace BL.Interfaces
{
    /// <summary>Users of the current tenant only.</summary>
    public interface IUserService
    {
        Task<IReadOnlyList<UserResponse>> GetAllAsync();
        /// <summary>Names only, for everyone in the firm.</summary>
        Task<IReadOnlyList<ColleagueResponse>> GetColleaguesAsync();
        Task<UserResponse?> GetByEmailAsync(string email);

        /// <summary>Creates a user in the current tenant, or updates name and roles of one that is already in it.</summary>
        Task<UserResponse> CreateOrUpdateAsync(UserRequest dto);

        Task DeactivateAsync(Guid id);

        /// <summary>Lets someone who left sign in again, with the password and second factor they had. Their devices stay revoked.</summary>
        Task ReactivateAsync(Guid id);

        /// <summary>For a lost phone: removes the authenticator app, recovery codes and passkeys. They set up a new app after their next password.</summary>
        Task ResetMfaAsync(Guid id);

        /// <summary>A new invitation for someone who never set a password. Earlier ones stop working.</summary>
        Task<InvitationResponse> InviteAsync(Guid id);

        /// <summary>Sets the first password of an invited person, who is not signed in yet. Null when the invitation does not count (any more).</summary>
        Task<AppUser?> AcceptInvitationAsync(Guid id, string token, string password);
    }
}
