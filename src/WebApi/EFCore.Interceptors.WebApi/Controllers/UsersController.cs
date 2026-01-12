using EFCore.Interceptors.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace EFCore.Interceptors.WebApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UsersController(
    IUserService userService, 
    ILogger<UsersController> logger
) : ControllerBase
{
    [HttpGet("{id}")]
    public async Task<ActionResult> GetUser(int id)
    {
        logger.LogInformation("API: Getting user with ID: {UserId}", id);

        var user = await userService.GetUserByIdAsync(id);
        if (user == null)
        {
            logger.LogWarning("API: User not found with ID: {UserId}", id);
            return NotFound($"User with ID {id} not found");
        }

        return Ok(user);
    }

    [HttpGet]
    public async Task<ActionResult> GetUsers()
    {
        logger.LogInformation("API: Getting all users");

        var users = await userService.GetAllUsersAsync();
        return Ok(users);
    }

    [HttpPost]
    public async Task<ActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        logger.LogInformation("API: Creating user with email: {Email}", request.Email);

        try
        {
            var user = await userService.CreateUserAsync(
                request.FirstName, 
                request.LastName, 
                request.Email, 
                request.DateOfBirth);

            logger.LogInformation("API: User created successfully with ID: {UserId}", user.Id);
            return CreatedAtAction(nameof(GetUser), new { id = user.Id }, user);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "API: Error creating user with email: {Email}", request.Email);
            return StatusCode(500, "An error occurred while creating the user");
        }
    }

    [HttpPut("{id}")]
    public async Task<ActionResult> UpdateUser(int id, [FromBody] UpdateUserRequest request)
    {
        logger.LogInformation("API: Updating user with ID: {UserId}", id);

        var success = await userService.UpdateUserAsync(
            id, 
            request.FirstName, 
            request.LastName, 
            request.Email);

        if (!success)
        {
            logger.LogWarning("API: Failed to update user with ID: {UserId}", id);
            return NotFound($"User with ID {id} not found");
        }

        logger.LogInformation("API: User updated successfully with ID: {UserId}", id);
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult> DeleteUser(int id)
    {
        logger.LogInformation("API: Deleting user with ID: {UserId}", id);

        var success = await userService.DeleteUserAsync(id);

        if (!success)
        {
            logger.LogWarning("API: Failed to delete user with ID: {UserId}", id);
            return NotFound($"User with ID {id} not found");
        }

        logger.LogInformation("API: User deleted successfully with ID: {UserId}", id);
        return NoContent();
    }
}

public class CreateUserRequest
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime DateOfBirth { get; set; }
}

public class UpdateUserRequest
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}
