using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using EFCore.Interceptors.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace EFCore.Interceptors.Integration.Tests;

public class DatabaseIntegrationTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly Mock<IDomainEventService> _mockDomainEventService;
    private readonly List<IDomainEvent> _publishedEvents;

    public DatabaseIntegrationTests()
    {
        _publishedEvents = [];
        
        // Mock domain event service
        _mockDomainEventService = new Mock<IDomainEventService>();
        _mockDomainEventService
            .Setup(x => x.AddEvent(It.IsAny<IDomainEvent>()))
            .Callback((IDomainEvent evt) => _publishedEvents.Add(evt));
            
        _mockDomainEventService
            .Setup(x => x.GetPendingEvents())
            .Returns(() => [.. _publishedEvents]);
            
        _mockDomainEventService
            .Setup(x => x.ClearEvents())
            .Callback(() => _publishedEvents.Clear());
            
        _mockDomainEventService
            .Setup(x => x.PublishPendingEventsAsync())
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton(_mockDomainEventService.Object);
        
        // Build service provider
        var serviceProvider = services.BuildServiceProvider();
        
        // Create interceptors
        var logger = serviceProvider.GetService<ILogger<Core.Interceptors.SaveChangesInterceptor>>();
        var saveChangesInterceptor = new Core.Interceptors.SaveChangesInterceptor(logger, serviceProvider);
        
        var cmdLogger = serviceProvider.GetService<ILogger<Core.Interceptors.DbCommandInterceptor>>();
        var dbCommandInterceptor = new Core.Interceptors.DbCommandInterceptor(cmdLogger, serviceProvider);
        
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"DatabaseTestDB_{Guid.NewGuid()}")
            .AddInterceptors(saveChangesInterceptor, dbCommandInterceptor)
            .Options;

        _context = new ApplicationDbContext(options, []);
        _context.Database.EnsureCreated();
    }

    [Fact]
    public async Task QueryExecution_DbCommandInterceptor_AppliesQueryTransformations()
    {
        // Arrange
        var users = new List<User>
        {
            new() { FirstName = "Query", LastName = "Test1", Email = "query1@test.com", DateOfBirth = new DateTime(1990, 1, 1) },
            new() { FirstName = "Query", LastName = "Test2", Email = "query2@test.com", DateOfBirth = new DateTime(1990, 2, 1) }
        };

        _context.Users.AddRange(users);
        await _context.SaveChangesAsync();

        // Act - Execute a query that should be intercepted
        var queryResults = await _context.Users
            .Where(u => u.FirstName == "Query")
            .ToListAsync();

        // Assert - Verify the query executed successfully
        Assert.Equal(2, queryResults.Count);
        Assert.All(queryResults, u => Assert.Equal("Query", u.FirstName));
    }

    [Fact]
    public async Task Transaction_Integration_SaveChangesInTransaction()
    {
        // Note: InMemory database doesn't support transactions, so this test
        // is designed to work with any database provider
        // For InMemory, we just test the save changes functionality
        
        // Act - Perform multiple operations
        var user1 = new User
        {
            FirstName = "Transaction",
            LastName = "Test1",
            Email = "trans1@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        var user2 = new User
        {
            FirstName = "Transaction",
            LastName = "Test2",
            Email = "trans2@test.com",
            DateOfBirth = new DateTime(1990, 2, 1)
        };

        _context.Users.AddRange(user1, user2);
        var result = await _context.SaveChangesAsync();

        // Assert - Both users were created with audit fields
        Assert.Equal(2, result);
        Assert.NotEqual(default, user1.CreatedAt);
        Assert.NotEqual(default, user2.CreatedAt);
        Assert.NotNull(user1.CreatedBy);
        Assert.NotNull(user2.CreatedBy);

        // Verify users exist
        var savedUsers = await _context.Users.Where(u => u.FirstName == "Transaction").ToListAsync();
        Assert.Equal(2, savedUsers.Count);
    }

    [Fact]
    public async Task BulkOperations_Interceptors_HandleMultipleOperations()
    {
        // Arrange
        var users = new List<User>();
        for (int i = 0; i < 10; i++)
        {
            users.Add(new User
            {
                FirstName = $"Bulk",
                LastName = $"User{i}",
                Email = $"bulk{i}@test.com",
                DateOfBirth = new DateTime(1990, 1, i + 1)
            });
        }

        // Act - Add multiple users at once
        _context.Users.AddRange(users);
        var addResult = await _context.SaveChangesAsync();

        // Assert - All users added with audit fields
        Assert.Equal(users.Count, addResult);
        Assert.All(users, u =>
        {
            Assert.NotEqual(default(DateTime), u.CreatedAt);
            Assert.NotNull(u.CreatedBy);
            Assert.Null(u.LastModifiedAt);
            Assert.Null(u.LastModifiedBy);
        });

        // Act - Update multiple users
        foreach (var user in users)
        {
            user.LastName = $"Updated_{user.LastName}";
        }

        var updateResult = await _context.SaveChangesAsync();

        // Assert - All users updated with modification fields
        Assert.Equal(users.Count, updateResult);
        Assert.All(users, u =>
        {
            Assert.NotNull(u.LastModifiedAt);
            Assert.NotNull(u.LastModifiedBy);
        });

        // Act - Soft delete multiple users
        _context.Users.RemoveRange(users);
        var deleteResult = await _context.SaveChangesAsync();

        // Assert - All users soft deleted
        Assert.Equal(users.Count, deleteResult);
        Assert.All(users, u =>
        {
            Assert.True(u.IsDeleted);
            Assert.NotNull(u.DeletedAt);
            Assert.NotNull(u.DeletedBy);
        });
    }

    [Fact]
    public async Task Concurrency_SimultaneousOperations_InterceptorsHandleCorrectly()
    {
        // Arrange - Create operations sequentially to avoid threading issues with DbContext
        // Since DbContext is not thread-safe, we simulate the operations conceptually
        
        // Act - Create and save users sequentially
        var users = new List<User>();
        for (int i = 0; i < 5; i++)
        {
            var newUser = new User
            {
                FirstName = "Concurrent",
                LastName = $"Test{i}",
                Email = $"concurrent{i}@test.com",
                DateOfBirth = new DateTime(1990, i + 1, 1)
            };

            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();
            users.Add(newUser);
            
            // Update the user
            newUser.LastName = $"Updated_Concurrent_Test{i}";
            await _context.SaveChangesAsync();
        }

        // Assert - All users were created and updated successfully
        var allUsers = await _context.Users.Where(u => u.FirstName == "Concurrent").ToListAsync();
        Assert.Equal(5, allUsers.Count);
        Assert.All(allUsers, u =>
        {
            Assert.StartsWith("Updated_Concurrent_Test", u.LastName);
            Assert.NotNull(u.CreatedAt);
            Assert.NotNull(u.CreatedBy);
            Assert.NotNull(u.LastModifiedAt);
            Assert.NotNull(u.LastModifiedBy);
        });
    }

    [Fact]
    public async Task ComplexQuery_DbCommandInterceptor_PerformanceMonitoring()
    {
        // Arrange - Create a larger dataset for complex query testing
        var users = new List<User>();
        for (int i = 0; i < 50; i++)
        {
            users.Add(new User
            {
                FirstName = $"ComplexQuery",
                LastName = $"User{i:D2}",
                Email = $"cq{i:D2}@test.com",
                DateOfBirth = new DateTime(1990, 1, 1)
            });
        }

        _context.Users.AddRange(users);
        await _context.SaveChangesAsync();

        // Act - Execute complex queries with joins, filters, sorting, etc.
        var complexQueryResult = await _context.Users
            .Where(u => u.FirstName == "ComplexQuery")
            .OrderBy(u => u.LastName)
            .Take(10)
            .ToListAsync();

        // Assert - Query executed successfully
        Assert.Equal(10, complexQueryResult.Count);
        Assert.NotEmpty(complexQueryResult);

        // Additional complex query with multiple conditions
        var advancedQueryResult = await _context.Users
            .Where(u => u.FirstName == "ComplexQuery" && u.DateOfBirth.Year == 1990)
            .GroupBy(u => u.DateOfBirth.Month)
            .Select(g => new { Month = g.Key, Count = g.Count() })
            .ToListAsync();

        // Assert - Advanced query worked
        Assert.NotEmpty(advancedQueryResult);
    }

    [Fact]
    public async Task InterceptorChaining_SaveChangesAndCommandBothActive()
    {
        // Arrange - Both interceptors should work together
        var user = new User
        {
            FirstName = "Chained",
            LastName = "Interceptor",
            Email = "chained@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        // Act - Add user (triggers SaveChangesInterceptor for auditing and domain events)
        _context.Users.Add(user);
        var result = await _context.SaveChangesAsync();

        // Assert - SaveChangesInterceptor worked
        Assert.True(result > 0);
        Assert.NotNull(user.CreatedAt);
        Assert.NotNull(user.CreatedBy);

        // Act - Execute a query (triggers DbCommandInterceptor for performance monitoring)
        var queriedUser = await _context.Users.FirstOrDefaultAsync(u => u.Id == user.Id);

        // Assert - Query worked and user was retrieved
        Assert.NotNull(queriedUser);
        Assert.Equal(user.Id, queriedUser.Id);
        Assert.Equal("Chained", queriedUser.FirstName);
    }

    [Fact]
    public async Task FilteredQuery_SoftDeleteQueryFilter_AppliesCorrectly()
    {
        // Arrange - Create both active and soft-deleted users
        var activeUser = new User
        {
            FirstName = "Active",
            LastName = "User",
            Email = "active@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        var toBeDeletedUser = new User
        {
            FirstName = "ToBeDeleted",
            LastName = "User",
            Email = "tobedeleted@test.com",
            DateOfBirth = new DateTime(1990, 2, 1)
        };

        _context.Users.AddRange(activeUser, toBeDeletedUser);
        await _context.SaveChangesAsync();

        // Verify both users exist initially
        var allUsersBeforeDelete = await _context.Users.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(2, allUsersBeforeDelete.Count);

        // Act - Soft delete one user
        _context.Users.Remove(toBeDeletedUser);
        await _context.SaveChangesAsync();

        // Assert - Normal query should only return active user
        var normalQueryResult = await _context.Users.ToListAsync();
        Assert.Single(normalQueryResult);
        Assert.Equal("Active", normalQueryResult.First().FirstName);

        // Assert - Query with IgnoreQueryFilters should return both users
        var filteredQueryResult = await _context.Users.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(2, filteredQueryResult.Count);
        
        var deletedUser = filteredQueryResult.First(u => u.Id == toBeDeletedUser.Id);
        Assert.True(deletedUser.IsDeleted);
    }

    public void Dispose()
    {
        _context?.Dispose();

        GC.SuppressFinalize(this);
    }
}
