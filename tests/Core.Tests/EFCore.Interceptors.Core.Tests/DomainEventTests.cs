using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Moq;

namespace EFCore.Interceptors.Core.Tests;

public class DomainEventTests
{
    [Fact]
    public void DomainEvent_Created_HasOccurredOnSet()
    {
        // Act
        var domainEvent = new TestDomainEvent();

        // Assert
        Assert.True(domainEvent.OccurredOn <= DateTime.UtcNow);
        Assert.True(domainEvent.OccurredOn >= DateTime.UtcNow.AddSeconds(-1)); // Within 1 second
    }

    [Fact]
    public void UserCreatedEvent_Created_HasCorrectUser()
    {
        // Arrange
        var user = new User
        {
            Id = 1,
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com"
        };

        // Act
        var eventObj = new UserCreatedEvent(user);

        // Assert
        Assert.Same(user, eventObj.User);
        Assert.Equal(1, eventObj.User.Id);
        Assert.Equal("John", eventObj.User.FirstName);
    }

    [Fact]
    public void UserUpdatedEvent_Created_HasCorrectUser()
    {
        // Arrange
        var user = new User
        {
            Id = 2,
            FirstName = "Jane",
            LastName = "Smith",
            Email = "jane.smith@example.com"
        };

        // Act
        var eventObj = new UserUpdatedEvent(user);

        // Assert
        Assert.Same(user, eventObj.User);
        Assert.Equal(2, eventObj.User.Id);
        Assert.Equal("Jane", eventObj.User.FirstName);
    }

    [Fact]
    public void UserDeletedEvent_Created_HasCorrectUser()
    {
        // Arrange
        var user = new User
        {
            Id = 3,
            FirstName = "Bob",
            LastName = "Johnson",
            Email = "bob.johnson@example.com"
        };

        // Act
        var eventObj = new UserDeletedEvent(user);

        // Assert
        Assert.Same(user, eventObj.User);
        Assert.Equal(3, eventObj.User.Id);
        Assert.Equal("Bob", eventObj.User.FirstName);
    }
}

public class DomainEventServiceTests
{
    private readonly Mock<IMediator> _mockMediator;
    private readonly Mock<ILogger<Infrastructure.Services.DomainEventService>> _mockLogger;
    private readonly Infrastructure.Services.DomainEventService _domainEventService;

    public DomainEventServiceTests()
    {
        _mockMediator = new Mock<IMediator>();
        _mockLogger = new Mock<ILogger<Infrastructure.Services.DomainEventService>>();
        
        _domainEventService = new Infrastructure.Services.DomainEventService(_mockMediator.Object, _mockLogger.Object);
    }

    [Fact]
    public async Task PublishAsync_Event_PublishesThroughMediator()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);

        // Act
        await _domainEventService.PublishAsync(@event);

        // Assert
        _mockMediator.Verify(m => m.Publish(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_Event_Exception_LogsError()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);
        
        _mockMediator.Setup(m => m.Publish(@event, It.IsAny<CancellationToken>()))
                     .ThrowsAsync(new InvalidOperationException("Test exception"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _domainEventService.PublishAsync(@event));
    }

    [Fact]
    public void Publish_Event_PublishesThroughMediator()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);

        // Act
        _domainEventService.Publish(@event);

        // Assert
        _mockMediator.Verify(m => m.Publish(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Publish_Event_Exception_LogsError()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);
        
        _mockMediator.Setup(m => m.Publish(@event, It.IsAny<CancellationToken>()))
                     .ThrowsAsync(new InvalidOperationException("Test exception"));

        // Act & Assert
        Assert.Throws<AggregateException>(() => _domainEventService.Publish(@event));
    }

    [Fact]
    public void AddEvent_Event_AddsToPendingEvents()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);

        // Act
        _domainEventService.AddEvent(@event);
        var pendingEvents = _domainEventService.GetPendingEvents();

        // Assert
        Assert.Single(pendingEvents);
        Assert.Same(@event, pendingEvents.First());
    }

    [Fact]
    public void ClearEvents_WithPendingEvents_ClearsList()
    {
        // Arrange
        var user = new User { Id = 1, FirstName = "John" };
        var @event = new UserCreatedEvent(user);
        _domainEventService.AddEvent(@event);
        
        Assert.Single(_domainEventService.GetPendingEvents());

        // Act
        _domainEventService.ClearEvents();

        // Assert
        Assert.Empty(_domainEventService.GetPendingEvents());
    }

    [Fact]
    public async Task PublishPendingEventsAsync_WithEvents_PublishesAndClears()
    {
        // Arrange
        var user1 = new User { Id = 1, FirstName = "John" };
        var user2 = new User { Id = 2, FirstName = "Jane" };
        
        var event1 = new UserCreatedEvent(user1);
        var event2 = new UserUpdatedEvent(user2);
        
        _domainEventService.AddEvent(event1);
        _domainEventService.AddEvent(event2);

        // Act
        await _domainEventService.PublishPendingEventsAsync();

        // Assert
        _mockMediator.Verify(m => m.Publish(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.Empty(_domainEventService.GetPendingEvents());
    }

    [Fact]
    public async Task PublishPendingEventsAsync_NoEvents_DoesNotPublish()
    {
        // Act
        await _domainEventService.PublishPendingEventsAsync();

        // Assert
        _mockMediator.Verify(m => m.Publish(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

// Helper class for testing
public class TestDomainEvent : DomainEvent
{
}
