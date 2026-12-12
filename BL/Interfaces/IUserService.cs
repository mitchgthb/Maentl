using DTO;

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

        Task<bool> DeactivateAsync(string email);
    }
}
