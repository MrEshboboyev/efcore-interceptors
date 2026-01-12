using EFCore.Interceptors.Application.Services;
using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using EFCore.Interceptors.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EFCore.Interceptors.Infrastructure.Services;

public class UserService(
    ApplicationDbContext context,
    IDomainEventService domainEventService,
    ILogger<UserService> logger
) : IUserService
{
    public async Task<User> CreateUserAsync(
        string firstName, 
        string lastName,
        string email,
        DateTime dateOfBirth)
    {
        logger.LogInformation("Creating user: {Email}", email);

        var user = new User
        {
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            DateOfBirth = dateOfBirth
        };

        context.Users.Add(user);
        await context.SaveChangesAsync();

        // Publish any pending domain events
        await domainEventService.PublishPendingEventsAsync();

        logger.LogInformation("User created successfully with ID: {UserId}", user.Id);
        return user;
    }

    public async Task<User?> GetUserByIdAsync(int id)
    {
        logger.LogDebug("Fetching user with ID: {UserId}", id);

        var user = await context.Users
            .FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);

        if (user == null)
        {
            logger.LogWarning("User not found with ID: {UserId}", id);
            return null;
        }

        logger.LogDebug("User fetched successfully with ID: {UserId}", id);
        return user;
    }

    public async Task<IEnumerable<User>> GetAllUsersAsync()
    {
        logger.LogDebug("Fetching all users");

        var users = await context.Users
            .Where(u => !u.IsDeleted)
            .ToListAsync();

        logger.LogDebug("Fetched {Count} users", users.Count);
        return users;
    }

    public async Task<bool> UpdateUserAsync(int id, string firstName, string lastName, string email)
    {
        logger.LogInformation("Updating user with ID: {UserId}", id);

        var user = await context.Users
            .FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);

        if (user == null)
        {
            logger.LogWarning("Cannot update user. User not found with ID: {UserId}", id);
            return false;
        }

        user.FirstName = firstName;
        user.LastName = lastName;
        user.Email = email;

        await context.SaveChangesAsync();

        // Publish any pending domain events
        await domainEventService.PublishPendingEventsAsync();

        logger.LogInformation("User updated successfully with ID: {UserId}", id);
        return true;
    }

    public async Task<bool> DeleteUserAsync(int id)
    {
        logger.LogInformation("Deleting user with ID: {UserId}", id);

        var user = await context.Users
            .FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);

        if (user == null)
        {
            logger.LogWarning("Cannot delete user. User not found with ID: {UserId}", id);
            return false;
        }

        // Due to the soft delete interceptor, this will update the IsDeleted flag
        context.Users.Remove(user);
        await context.SaveChangesAsync();

        // Publish any pending domain events
        await domainEventService.PublishPendingEventsAsync();

        logger.LogInformation("User soft-deleted successfully with ID: {UserId}", id);
        return true;
    }
}
