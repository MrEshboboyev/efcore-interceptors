using EFCore.Interceptors.Application.Services;
using EFCore.Interceptors.Infrastructure.Context;
using EFCore.Interceptors.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

// Configure Serilog
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.File("logs/demo-.txt", rollingInterval: RollingInterval.Day)
    .CreateLogger();

try
{
    Console.WriteLine("Starting EF Core Interceptors Demo...");

    // Setup dependency injection
    var host = Host.CreateDefaultBuilder()
        .ConfigureServices((context, services) =>
        {
            // Add logging
            services.AddLogging(builder =>
            {
                builder.AddSerilog();
            });

            // Add MediatR for domain events
            services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<Program>());
            
            // Add HTTP context accessor (needed by interceptors)
            services.AddHttpContextAccessor();
            
            // Add persistence with interceptors
            services.AddPersistence("Server=(localdb)\\mssqllocaldb;Database=EFCoreInterceptorsDemoDb;Trusted_Connection=true;MultipleActiveResultSets=true;");
        })
        .UseSerilog()
        .Build();

    // Get required services
    var serviceProvider = host.Services;
    var userService = serviceProvider.GetRequiredService<IUserService>();
    var context = serviceProvider.GetRequiredService<ApplicationDbContext>();
    
    // Ensure database is created
    await context.Database.EnsureCreatedAsync();
    
    Console.WriteLine("Database created successfully.");
    
    // Demonstrate SaveChangesInterceptor features
    Console.WriteLine("\n--- Demonstrating SaveChangesInterceptor ---");
    
    // 1. Automatic Auditing
    Console.WriteLine("1. Creating a user (automatic auditing)...");
    var newUser = await userService.CreateUserAsync(
        "John",
        "Doe",
        "john.doe@example.com",
        new DateTime(1990, 5, 15));
    
    Console.WriteLine($"   Created user: {newUser.FirstName} {newUser.LastName}, ID: {newUser.Id}");
    Console.WriteLine($"   Created at: {newUser.CreatedAt}, Created by: {newUser.CreatedBy}");
    
    // 2. Update user (last modified tracking)
    Console.WriteLine("\n2. Updating user (automatic last modified tracking)...");
    var updateSuccess = await userService.UpdateUserAsync(newUser.Id, "Jane", "Smith", "jane.smith@example.com");
    
    if (updateSuccess)
    {
        var updatedUser = await userService.GetUserByIdAsync(newUser.Id);
        if (updatedUser != null)
        {
            Console.WriteLine($"   Updated user: {updatedUser.FirstName} {updatedUser.LastName}");
            Console.WriteLine($"   Last modified at: {updatedUser.LastModifiedAt}, Last modified by: {updatedUser.LastModifiedBy}");
        }
    }
    
    // 3. Soft Delete
    Console.WriteLine("\n3. Deleting user (soft delete - record will be marked as deleted, not physically removed)...");
    var deleteSuccess = await userService.DeleteUserAsync(newUser.Id);
    
    if (deleteSuccess)
    {
        Console.WriteLine("   User marked as deleted successfully");
        
        // Try to get the deleted user (should return null due to query filter)
        var deletedUser = await userService.GetUserByIdAsync(newUser.Id);
        if (deletedUser == null)
        {
            Console.WriteLine("   User is no longer returned by queries (soft delete works)");
        }
        else
        {
            Console.WriteLine($"   User still exists in DB but IsDeleted: {deletedUser.IsDeleted}");
        }
    }
    
    // 4. Direct DB query to show soft delete worked
    Console.WriteLine("\n4. Querying directly from database to confirm soft delete...");
    var allUsersInDb = await context.Users.IgnoreQueryFilters().ToListAsync(); // Ignore soft delete filter
    var softDeletedUser = allUsersInDb.FirstOrDefault(u => u.Id == newUser.Id);
    if (softDeletedUser != null)
    {
        Console.WriteLine($"   User exists in DB with IsDeleted: {softDeletedUser.IsDeleted}, DeletedAt: {softDeletedUser.DeletedAt}");
    }
    
    Console.WriteLine("\n--- Demonstrating DbCommandInterceptor ---");
    Console.WriteLine("DbCommandInterceptor is working in the background...");
    Console.WriteLine("- Query tagging: SQL commands will include correlation/user info");
    Console.WriteLine("- Performance profiling: Slow queries (>500ms) will be logged as warnings");
    Console.WriteLine("- Query transformation: Hints like OPTION(RECOMPILE) may be added to queries");
    
    Console.WriteLine("\n--- Demonstrating Domain Events ---");
    Console.WriteLine("Domain events are automatically triggered by the SaveChangesInterceptor:");
    Console.WriteLine("- UserCreatedEvent fired when user is created");
    Console.WriteLine("- UserUpdatedEvent fired when user is updated");
    Console.WriteLine("- UserDeletedEvent fired when user is soft deleted");
    
    Console.WriteLine("\nDemo completed successfully!");
    Console.WriteLine("Check the logs for detailed interceptor activity.");
}
catch (Exception ex)
{
    Log.Fatal(ex, "An unhandled exception occurred during the demo");
    Console.WriteLine($"Error: {ex.Message}");
}
finally
{
    Log.CloseAndFlush();
}
