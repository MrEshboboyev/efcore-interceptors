using EFCore.Interceptors.Core.Entities;

namespace EFCore.Interceptors.Application.Services;

public interface IUserService
{
    Task<User> CreateUserAsync(string firstName, string lastName, string email, DateTime dateOfBirth);
    Task<User?> GetUserByIdAsync(int id);
    Task<IEnumerable<User>> GetAllUsersAsync();
    Task<bool> UpdateUserAsync(int id, string firstName, string lastName, string email);
    Task<bool> DeleteUserAsync(int id);
}
