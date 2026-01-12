using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using EFCore.Interceptors.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace EFCore.Interceptors.Integration.Tests;

public class InterceptorIntegrationTests : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly ApplicationDbContext _context;
    private readonly List<string> _loggedMessages;
    private readonly Mock<IDomainEventService> _mockDomainEventService;

    public InterceptorIntegrationTests()
    {
        _loggedMessages = [];
        
        // Setup service collection
        var services = new ServiceCollection();
        
        // Mock domain event service to track published events
        _mockDomainEventService = new Mock<IDomainEventService>();
        var publishedEvents = new List<IDomainEvent>();
        
        _mockDomainEventService
            .Setup(x => x.AddEvent(It.IsAny<IDomainEvent>()))
            .Callback((IDomainEvent evt) => publishedEvents.Add(evt));
            
        _mockDomainEventService
            .Setup(x => x.GetPendingEvents())
            .Returns(() => publishedEvents.ToList());
            
        _mockDomainEventService
            .Setup(x => x.ClearEvents())
            .Callback(() => publishedEvents.Clear());
            
        _mockDomainEventService
            .Setup(x => x.PublishPendingEventsAsync())
            .Returns(Task.CompletedTask)
            .Callback(() => publishedEvents.Clear());

        // Setup logging to capture messages
        services.AddLogging(builder =>
        {
            builder.AddProvider(new TestLoggerProvider(_loggedMessages));
        });

        // Register mock domain event service
        services.AddSingleton<IDomainEventService>(_mockDomainEventService.Object);

        // Build service provider
        var serviceProvider = services.BuildServiceProvider();
        
        // Create interceptors
        var logger = serviceProvider.GetService<ILogger<Core.Interceptors.SaveChangesInterceptor>>();
        var saveChangesInterceptor = new Core.Interceptors.SaveChangesInterceptor(logger, serviceProvider);
        
        var cmdLogger = serviceProvider.GetService<ILogger<Core.Interceptors.DbCommandInterceptor>>();
        var dbCommandInterceptor = new Core.Interceptors.DbCommandInterceptor(cmdLogger, serviceProvider);
        
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"TestDB_{Guid.NewGuid()}")
            .AddInterceptors(saveChangesInterceptor, dbCommandInterceptor)
            .Options;

        _context = new ApplicationDbContext(options, []);
        
        // Seed initial data
        _context.Database.EnsureCreated();
        
        _serviceProvider = serviceProvider;
    }

    [Fact]
    public async Task SaveChangesInterceptor_AuditTrail_CreatesAndUpdatesAuditFields()
    {
        // Arrange
        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        // Act
        _context.Users.Add(user);
        var saveResult = await _context.SaveChangesAsync();

        // Assert
        Assert.True(saveResult > 0);
        Assert.NotEqual(default, user.CreatedAt);
        Assert.NotNull(user.CreatedBy);
        Assert.Null(user.LastModifiedAt);
        Assert.Null(user.LastModifiedBy);

        // Modify the user
        user.FirstName = "Jane";
        var updateResult = await _context.SaveChangesAsync();

        // Assert updated fields
        Assert.True(updateResult > 0);
        Assert.NotNull(user.LastModifiedAt);
        Assert.NotNull(user.LastModifiedBy);
        Assert.Equal("Jane", user.FirstName);
    }

    [Fact]
    public async Task SaveChangesInterceptor_SoftDelete_MarksAsDeletedInsteadOfRemoving()
    {
        // Arrange
        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };
        
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        // Ensure the user is in the database
        var userId = user.Id;
        Assert.True(userId > 0);

        // Act - Delete the user (should trigger soft delete)
        _context.Users.Remove(user);
        await _context.SaveChangesAsync();

        // Assert - User should still exist but marked as deleted
        var deletedUser = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId);
        Assert.NotNull(deletedUser);
        Assert.True(deletedUser.IsDeleted);
        Assert.NotNull(deletedUser.DeletedAt);
        Assert.NotNull(deletedUser.DeletedBy);

        // Verify user is filtered out by default query filter
        var nonDeletedUser = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        Assert.Null(nonDeletedUser);
    }

    [Fact]
    public async Task SaveChangesInterceptor_DomainEvents_PublishesAppropriateEvents()
    {
        // Arrange
        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        // Act - Add user (should trigger UserCreatedEvent)
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        // Verify UserCreatedEvent was added
        _mockDomainEventService.Verify(x => x.AddEvent(It.IsAny<UserCreatedEvent>()), Times.Once);

        // Reset mock for next operation
        _mockDomainEventService.ResetCalls();

        // Act - Update user (should trigger UserUpdatedEvent)
        user.FirstName = "Jane";
        await _context.SaveChangesAsync();

        // Verify UserUpdatedEvent was added
        _mockDomainEventService.Verify(x => x.AddEvent(It.IsAny<UserUpdatedEvent>()), Times.Once);

        // Reset mock for next operation
        _mockDomainEventService.ResetCalls();

        // Act - Soft delete user (should trigger UserDeletedEvent)
        _context.Users.Remove(user);
        await _context.SaveChangesAsync();

        // Verify UserDeletedEvent was added
        _mockDomainEventService.Verify(x => x.AddEvent(It.IsAny<UserDeletedEvent>()), Times.Once);
    }

    [Fact]
    public async Task DbCommandInterceptor_PerformanceLogging_LogsQueries()
    {
        // Arrange - Clear any previous logs
        _loggedMessages.Clear();

        // Act - Execute a query that should be logged
        var users = await _context.Users.ToListAsync();

        // Assert - Check that query logging occurred
        var performanceLogs = _loggedMessages.Where(m => m.Contains("Query executed")).ToList();
        Assert.True(performanceLogs.Any());
    }

    [Fact]
    public async Task Interceptors_CompleteWorkflow_EverythingWorksTogether()
    {
        // Arrange
        var user = new User
        {
            FirstName = "Integration",
            LastName = "Test",
            Email = "integration.test@example.com",
            DateOfBirth = new DateTime(1995, 1, 1)
        };

        // Act - Add user (triggers creation, auditing, and domain event)
        _context.Users.Add(user);
        var addResult = await _context.SaveChangesAsync();

        // Verify audit fields were set
        Assert.True(addResult > 0);
        Assert.NotEqual(default(DateTime), user.CreatedAt);
        Assert.NotNull(user.CreatedBy);

        // Modify user (triggers update auditing and domain event)
        user.FirstName = "Updated";
        var updateResult = await _context.SaveChangesAsync();

        // Verify update fields were set
        Assert.True(updateResult > 0);
        Assert.NotNull(user.LastModifiedAt);
        Assert.NotNull(user.LastModifiedBy);

        // Store the ID before soft delete
        var userId = user.Id;

        // Soft delete user (triggers soft delete and domain event)
        _context.Users.Remove(user);
        var deleteResult = await _context.SaveChangesAsync();

        // Verify soft delete occurred
        Assert.True(deleteResult > 0);
        Assert.True(user.IsDeleted);
        Assert.NotNull(user.DeletedAt);
        Assert.NotNull(user.DeletedBy);

        // Verify user is no longer returned by normal queries (due to query filter)
        var normalQueryResult = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        Assert.Null(normalQueryResult);

        // Verify user still exists in database when ignoring filters
        var filteredQueryResult = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId);
        Assert.NotNull(filteredQueryResult);
        Assert.True(filteredQueryResult.IsDeleted);
    }

    [Fact]
    public async Task MultipleEntities_SimultaneousOperations_AllWorkCorrectly()
    {
        // Arrange
        var users = new List<User>
        {
            new User { FirstName = "User1", LastName = "Test1", Email = "user1@test.com", DateOfBirth = new DateTime(1990, 1, 1) },
            new User { FirstName = "User2", LastName = "Test2", Email = "user2@test.com", DateOfBirth = new DateTime(1990, 2, 1) },
            new User { FirstName = "User3", LastName = "Test3", Email = "user3@test.com", DateOfBirth = new DateTime(1990, 3, 1) }
        };

        // Act - Add multiple users at once
        _context.Users.AddRange(users);
        var result = await _context.SaveChangesAsync();

        // Assert - All users were added with audit fields
        Assert.Equal(users.Count, result);
        foreach (var user in users)
        {
            Assert.NotEqual(default(DateTime), user.CreatedAt);
            Assert.NotNull(user.CreatedBy);
            Assert.Null(user.LastModifiedAt);
            Assert.Null(user.LastModifiedBy);
        }

        // Modify multiple users
        foreach (var user in users)
        {
            user.LastName = $"Updated_{user.LastName}";
        }

        var updateResult = await _context.SaveChangesAsync();

        // Assert - All users were updated with modification fields
        Assert.Equal(users.Count, updateResult);
        foreach (var user in users)
        {
            Assert.NotNull(user.LastModifiedAt);
            Assert.NotNull(user.LastModifiedBy);
        }

        // Delete multiple users (soft delete)
        _context.Users.RemoveRange(users);
        var deleteResult = await _context.SaveChangesAsync();

        // Assert - All users were soft deleted
        Assert.Equal(users.Count, deleteResult);
        foreach (var user in users)
        {
            Assert.True(user.IsDeleted);
            Assert.NotNull(user.DeletedAt);
            Assert.NotNull(user.DeletedBy);
        }
    }

    public void Dispose()
    {
        _context?.Dispose();
        (_serviceProvider as IDisposable)?.Dispose();
    }
}

// Custom logger provider for capturing log messages during tests
public class TestLoggerProvider : ILoggerProvider
{
    private readonly List<string> _logMessages;

    public TestLoggerProvider(List<string> logMessages)
    {
        _logMessages = logMessages;
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new TestLogger(_logMessages);
    }

    public void Dispose()
    {
        // No resources to dispose in this simple implementation
    }
}

public class TestLogger : ILogger
{
    private readonly List<string> _logMessages;

    public TestLogger(List<string> logMessages)
    {
        _logMessages = logMessages;
    }

    public IDisposable BeginScope<TState>(TState state) => throw new NotImplementedException();

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
    {
        var message = formatter(state, exception);
        _logMessages.Add(message);
    }
}
