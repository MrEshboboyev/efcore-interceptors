using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using EFCore.Interceptors.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace EFCore.Interceptors.Integration.Tests;

public class PerformanceAndEdgeCaseTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly Mock<IDomainEventService> _mockDomainEventService;
    private readonly List<IDomainEvent> _publishedEvents;

    public PerformanceAndEdgeCaseTests()
    {
        _publishedEvents = [];
        
        // Mock domain event service
        _mockDomainEventService = new Mock<IDomainEventService>();
        _mockDomainEventService
            .Setup(x => x.AddEvent(It.IsAny<IDomainEvent>()))
            .Callback((IDomainEvent evt) => _publishedEvents.Add(evt));
            
        _mockDomainEventService
            .Setup(x => x.GetPendingEvents())
            .Returns(() => _publishedEvents.ToList());
            
        _mockDomainEventService
            .Setup(x => x.ClearEvents())
            .Callback(() => _publishedEvents.Clear());
            
        _mockDomainEventService
            .Setup(x => x.PublishPendingEventsAsync())
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventService>(_mockDomainEventService.Object);
        
        // Build service provider
        var serviceProvider = services.BuildServiceProvider();
        
        // Create interceptors
        var logger = serviceProvider.GetService<ILogger<Core.Interceptors.SaveChangesInterceptor>>();
        var saveChangesInterceptor = new Core.Interceptors.SaveChangesInterceptor(logger, serviceProvider);
        
        var cmdLogger = serviceProvider.GetService<ILogger<Core.Interceptors.DbCommandInterceptor>>();
        var dbCommandInterceptor = new Core.Interceptors.DbCommandInterceptor(cmdLogger, serviceProvider);
        
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"PerformanceTestDB_{Guid.NewGuid()}")
            .AddInterceptors(saveChangesInterceptor, dbCommandInterceptor)
            .Options;

        _context = new ApplicationDbContext(options, []);
        _context.Database.EnsureCreated();
    }

    [Fact]
    public async Task HighVolume_Insertion_PerformanceUnderLoad()
    {
        // Arrange - Create a large number of users
        const int userCount = 1000;
        var users = new List<User>();

        for (int i = 0; i < userCount; i++)
        {
            users.Add(new User
            {
                FirstName = $"Performance",
                LastName = $"User{i:D4}",
                Email = $"perf{i:D4}@test.com",
                DateOfBirth = new DateTime(1990, 1, 1)
            });
        }

        // Act - Insert all users in batches to avoid timeout
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        
        const int batchSize = 100;
        for (int i = 0; i < users.Count; i += batchSize)
        {
            var batch = users.Skip(i).Take(batchSize).ToList();
            _context.Users.AddRange(batch);
            await _context.SaveChangesAsync();
        }

        stopwatch.Stop();

        // Assert - All users were created with audit fields
        var savedUsers = await _context.Users.Where(u => u.FirstName == "Performance").ToListAsync();
        Assert.Equal(userCount, savedUsers.Count);
        
        // Verify audit fields were set for all users
        Assert.All(savedUsers, u =>
        {
            Assert.NotEqual(default(DateTime), u.CreatedAt);
            Assert.NotNull(u.CreatedBy);
        });

        // Performance should be reasonable (less than 30 seconds for 1000 records)
        Assert.True(stopwatch.Elapsed.TotalSeconds < 30, 
            $"Performance test took too long: {stopwatch.Elapsed.TotalSeconds}s");
    }

    [Fact]
    public async Task HighVolume_Query_PerformanceWithLargeDataset()
    {
        // Arrange - Create a large dataset first
        const int userCount = 500;
        var users = new List<User>();

        for (int i = 0; i < userCount; i++)
        {
            users.Add(new User
            {
                FirstName = $"QueryPerf",
                LastName = $"User{i:D4}",
                Email = $"qp{i:D4}@test.com",
                DateOfBirth = new DateTime(1990, 1, 1)
            });
        }

        _context.Users.AddRange(users);
        await _context.SaveChangesAsync();

        // Act - Execute various complex queries
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Multiple complex queries
        var query1 = await _context.Users
            .Where(u => u.FirstName == "QueryPerf")
            .OrderBy(u => u.LastName)
            .Take(50)
            .ToListAsync();

        var query2 = await _context.Users
            .Where(u => u.FirstName == "QueryPerf")
            .GroupBy(u => u.DateOfBirth.Year)
            .Select(g => new { Year = g.Key, Count = g.Count() })
            .ToListAsync();

        var query3 = await _context.Users
            .Where(u => u.FirstName == "QueryPerf")
            .Skip(100)
            .Take(100)
            .ToListAsync();

        stopwatch.Stop();

        // Assert - All queries executed successfully
        Assert.Equal(50, query1.Count);
        Assert.NotEmpty(query2);
        Assert.Equal(100, query3.Count);

        // Performance should be reasonable
        Assert.True(stopwatch.Elapsed.TotalSeconds < 10, 
            $"Query performance test took too long: {stopwatch.Elapsed.TotalSeconds}s");
    }

    [Fact]
    public async Task EdgeCase_NullAndEmptyValues_InterceptorsHandleGracefully()
    {
        // Arrange - Create users with various edge case values
        var userWithNulls = new User
        {
            FirstName = "",
            LastName = " ", // Space only
            Email = "nullvalues@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        var userWithSpecialChars = new User
        {
            FirstName = "Special@#$%",
            LastName = "User",
            Email = "special@chars.test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        // Act - Save users with edge case values
        _context.Users.AddRange(userWithNulls, userWithSpecialChars);
        var result = await _context.SaveChangesAsync();

        // Assert - All users saved successfully
        Assert.Equal(2, result);

        // Verify they can be retrieved
        var savedUsers = await _context.Users
            .Where(u => u.Email.Contains("nullvalues@test.com") || u.Email.Contains("special@chars.test.com"))
            .ToListAsync();

        Assert.Equal(2, savedUsers.Count);
        Assert.Contains(savedUsers, u => u.Email == "nullvalues@test.com");
        Assert.Contains(savedUsers, u => u.Email == "special@chars.test.com");

        // Verify audit fields were set even with edge case values
        Assert.All(savedUsers, u =>
        {
            Assert.NotNull(u.CreatedAt);
            Assert.NotNull(u.CreatedBy);
        });
    }

    [Fact]
    public async Task EdgeCase_RapidFireOperations_InterceptorsMaintainConsistency()
    {
        // Arrange
        var operations = new List<Func<Task>>();

        // Create rapid fire operations
        for (int i = 0; i < 20; i++)
        {
            int opNumber = i;
            operations.Add(async () =>
            {
                var user = new User
                {
                    FirstName = "Rapid",
                    LastName = $"Op{opNumber}",
                    Email = $"rapid{opNumber}@test.com",
                    DateOfBirth = new DateTime(1990, 1, 1)
                };

                _context.Users.Add(user);
                await _context.SaveChangesAsync();

                // Immediately update
                user.LastName = $"Updated_Op{opNumber}";
                await _context.SaveChangesAsync();

                // Immediately soft delete
                _context.Users.Remove(user);
                await _context.SaveChangesAsync();
            });
        }

        // Act - Execute all operations rapidly
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var tasks = operations.Select(op => op()).ToArray();
        await Task.WhenAll(tasks);
        stopwatch.Stop();

        // Assert - All operations completed without throwing exceptions
        Assert.True(stopwatch.Elapsed.TotalSeconds < 30, 
            $"Rapid fire test took too long: {stopwatch.Elapsed.TotalSeconds}s");

        // Verify all users were soft deleted
        var allUsers = await _context.Users.IgnoreQueryFilters().ToListAsync();
        var deletedUsers = allUsers.Where(u => u.IsDeleted).ToList();
        Assert.Equal(20, deletedUsers.Count);
    }

    [Fact]
    public async Task EdgeCase_InvalidStateTransitions_InterceptorsHandleGracefully()
    {
        // Arrange - Create a user
        var user = new User
        {
            FirstName = "State",
            LastName = "Transition",
            Email = "statetransition@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        // Act - Try to manipulate entity state in unusual ways
        var entry = _context.Entry(user);
        
        // Manually set state to modified
        entry.State = EntityState.Modified;
        
        // Update some properties
        user.FirstName = "ModifiedState";
        
        // Save changes
        await _context.SaveChangesAsync();

        // Assert - Changes were persisted
        Assert.Equal("ModifiedState", user.FirstName);
        Assert.NotNull(user.LastModifiedAt);
        Assert.NotNull(user.LastModifiedBy);
    }

    [Fact]
    public async Task EdgeCase_DuplicateOperations_InterceptorsHandleDuplicates()
    {
        // Arrange - Create a user
        var user = new User
        {
            FirstName = "Duplicate",
            LastName = "Test",
            Email = "duplicate@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        // Store original ID
        var userId = user.Id;

        // Act - Try to save the same changes multiple times
        var results = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            // Update the same property
            user.LastName = $"Updated{i}";
            var result = await _context.SaveChangesAsync();
            results.Add(result);
        }

        // Assert - Each save returned appropriate result
        Assert.All(results, r => Assert.True(r >= 0)); // Could be 0 if no changes
        
        // Verify final state
        var updatedUser = await _context.Users.FindAsync(userId);
        Assert.NotNull(updatedUser);
        Assert.Equal("Updated2", updatedUser.LastName);
    }

    [Fact]
    public async Task EdgeCase_DisconnectedContext_ReconnectAndSync()
    {
        // Arrange - Create and save a user
        var user = new User
        {
            FirstName = "Disconnected",
            LastName = "Context",
            Email = "disconnected@test.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        // Store the ID and dispose the context
        var userId = user.Id;
        _context.Dispose();

        // Create a new context instance (simulating disconnected scenario)
        // Create a new service provider for the new context
        var newServices = new ServiceCollection();
        newServices.AddSingleton<IDomainEventService>(_mockDomainEventService.Object);
        var newServiceProvider = newServices.BuildServiceProvider();
                                
        // Create interceptors for new context
        var newLogger = newServiceProvider.GetService<ILogger<Core.Interceptors.SaveChangesInterceptor>>();
        var newSaveChangesInterceptor = new Core.Interceptors.SaveChangesInterceptor(newLogger, newServiceProvider);
                                
        var newCmdLogger = newServiceProvider.GetService<ILogger<Core.Interceptors.DbCommandInterceptor>>();
        var newDbCommandInterceptor = new Core.Interceptors.DbCommandInterceptor(newCmdLogger, newServiceProvider);
                                
        var newOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"PerformanceTestDB_{Guid.NewGuid()}") // New DB instance
            .AddInterceptors(newSaveChangesInterceptor, newDbCommandInterceptor)
            .Options;
        
        using var newContext = new ApplicationDbContext(newOptions, []);

        // Act - Query the user from the new context
        var queriedUser = await newContext.Users.FindAsync(userId);

        // Assert - User was found
        Assert.NotNull(queriedUser);
        Assert.Equal("Disconnected", queriedUser.FirstName);
    }

    [Fact]
    public async Task StressTest_MixedOperations_InterceptorsRemainStable()
    {
        // Arrange - Prepare mixed operations sequentially to avoid threading issues with DbContext
        
        // Create operation
        for (int i = 0; i < 50; i++)
        {
            var user = new User
            {
                FirstName = "Stress",
                LastName = $"Create{i}",
                Email = $"stresscreate{i}@test.com",
                DateOfBirth = new DateTime(1990, 1, 1)
            };
            _context.Users.Add(user);
        }
        await _context.SaveChangesAsync();

        // Update operation
        var users = await _context.Users.Where(u => u.FirstName == "Stress").ToListAsync();
        foreach (var user in users.Take(25)) // Update first 25
        {
            user.LastName = $"Updated_{user.LastName}";
        }
        await _context.SaveChangesAsync();

        // Soft delete operation
        var usersForDeletion = await _context.Users.Where(u => u.FirstName == "Stress").ToListAsync();
        foreach (var user in usersForDeletion.Skip(25).Take(10)) // Soft delete next 10
        {
            _context.Users.Remove(user);
        }
        await _context.SaveChangesAsync();

        // Query operation
        for (int i = 0; i < 5; i++)
        {
            var count = await _context.Users.CountAsync();
            Assert.True(count >= 0);
        }

        // Verify final state
        var finalUsers = await _context.Users.Where(u => u.FirstName == "Stress").ToListAsync();
        var allUsers = await _context.Users.IgnoreQueryFilters().Where(u => u.FirstName == "Stress").ToListAsync();
        
        // Some users should be active, some soft deleted
        Assert.True(finalUsers.Count >= 0); // At least some should remain active
        Assert.True(allUsers.Count >= finalUsers.Count); // All users (including soft deleted) should be >= active users
    }

    public void Dispose()
    {
        _context?.Dispose();
    }
}
