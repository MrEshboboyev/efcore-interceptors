using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;

namespace EFCore.Interceptors.Core.Tests;

public class SaveChangesInterceptorTests
{
    private readonly Mock<ILogger<Interceptors.SaveChangesInterceptor>> _mockLogger;
    private readonly Mock<IServiceProvider> _mockServiceProvider;
    private readonly Mock<IDomainEventService> _mockDomainEventService;
    private readonly Interceptors.SaveChangesInterceptor _interceptor;

    public SaveChangesInterceptorTests()
    {
        _mockLogger = new Mock<ILogger<Interceptors.SaveChangesInterceptor>>();
        _mockDomainEventService = new Mock<IDomainEventService>();
        _mockServiceProvider = new Mock<IServiceProvider>();
        
        // Setup mock HttpContextAccessor to provide user identity
        var mockHttpContextAccessor = new Mock<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        var mockHttpContext = new Mock<Microsoft.AspNetCore.Http.HttpContext>();
        var mockUser = new Mock<System.Security.Claims.ClaimsPrincipal>();
        var mockIdentity = new Mock<System.Security.Claims.ClaimsIdentity>();
        
        mockIdentity.Setup(i => i.IsAuthenticated).Returns(true);
        mockIdentity.Setup(i => i.Name).Returns("TestUser");
        mockUser.Setup(u => u.Identity).Returns(mockIdentity.Object);
        mockHttpContext.Setup(ctx => ctx.User).Returns(mockUser.Object);
        mockHttpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(mockHttpContext.Object);
        
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(IDomainEventService)))
                           .Returns(_mockDomainEventService.Object);
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor)))
                           .Returns(mockHttpContextAccessor.Object);

        _interceptor = new Interceptors.SaveChangesInterceptor(_mockLogger.Object, _mockServiceProvider.Object);
    }

    [Fact]
    public void ProcessAuditing_AddedEntity_SetsAuditProperties()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        context.Users.Add(user);

        // Act
        context.SaveChanges();

        // Assert
        Assert.NotNull(user.CreatedAt);
        Assert.Equal("TestUser", user.CreatedBy); // From mocked context
        Assert.Null(user.LastModifiedAt);
        Assert.Null(user.LastModifiedBy);
    }

    [Fact]
    public void ProcessAuditing_ModifiedEntity_UpdatesLastModified()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1),
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            CreatedBy = "TestUser"
        };

        context.Users.Add(user);
        context.SaveChanges();

        // Reset the mock to track new interactions
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(IDomainEventService)))
                           .Returns(_mockDomainEventService.Object);

        // Modify the entity
        user.FirstName = "Jane";
        context.Entry(user).State = EntityState.Modified;

        // Act
        context.SaveChanges();

        // Assert
        Assert.NotNull(user.LastModifiedAt);
        Assert.Equal("TestUser", user.LastModifiedBy);
        // Original Created properties should remain unchanged
        Assert.NotEqual(DateTime.UtcNow.AddDays(-1), user.CreatedAt);
        Assert.Equal("TestUser", user.CreatedBy);
    }

    [Fact]
    public void ProcessSoftDeletes_DeletedEntity_SetsIsDeletedFlag()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        context.Users.Add(user);
        context.SaveChanges();

        // Act - Mark for deletion
        context.Users.Remove(user);
        context.SaveChanges();

        // Assert - Verify soft delete happened instead of hard delete
        Assert.True(user.IsDeleted);
        Assert.NotNull(user.DeletedAt);
        Assert.Equal("TestUser", user.DeletedBy);

        // Verify entity is still in the context and was saved (now in Unchanged state)
        var entry = context.Entry(user);
        Assert.Equal(EntityState.Unchanged, entry.State);
    }

    [Fact]
    public void ProcessDomainEvents_AddedEntity_AddsUserCreatedEvent()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        context.Users.Add(user);

        // Act
        context.SaveChanges();

        // Assert
        _mockDomainEventService.Verify(ds => ds.AddEvent(It.IsAny<UserCreatedEvent>()), Times.Once);
    }

    [Fact]
    public void ProcessDomainEvents_ModifiedEntity_AddsUserUpdatedEvent()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        context.Users.Add(user);
        context.SaveChanges();

        // Reset mock
        _mockDomainEventService.ResetCalls();

        // Modify the entity
        user.FirstName = "Jane";
        context.Entry(user).State = EntityState.Modified;

        // Act
        context.SaveChanges();

        // Assert
        _mockDomainEventService.Verify(ds => ds.AddEvent(It.IsAny<UserUpdatedEvent>()), Times.Once);
    }

    [Fact]
    public void ProcessDomainEvents_SoftDeletedEntity_AddsUserDeletedEvent()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new TestDbContext(options, _interceptor);

        var user = new User
        {
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            DateOfBirth = new DateTime(1990, 1, 1)
        };

        context.Users.Add(user);
        context.SaveChanges();

        // Reset mock
        _mockDomainEventService.ResetCalls();

        // Act - Mark for deletion
        context.Users.Remove(user);
        context.SaveChanges();

        // Assert
        _mockDomainEventService.Verify(ds => ds.AddEvent(It.IsAny<UserDeletedEvent>()), Times.Once);
    }
}

public class TestDbContext(
    DbContextOptions<TestDbContext> options,
    Interceptors.SaveChangesInterceptor interceptor
) : DbContext(options)
{
    public DbSet<User> Users { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.AddInterceptors(interceptor);
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FirstName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.LastName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Email).HasMaxLength(255).IsRequired();
            entity.HasIndex(e => e.Email).IsUnique();
            
            // Configure soft delete
            entity.HasQueryFilter(u => !u.IsDeleted);
        });

        base.OnModelCreating(modelBuilder);
    }
}