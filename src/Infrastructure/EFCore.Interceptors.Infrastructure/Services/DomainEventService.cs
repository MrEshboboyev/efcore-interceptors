using EFCore.Interceptors.Core.DomainEvents;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EFCore.Interceptors.Infrastructure.Services;

public class DomainEventService(
    IMediator mediator,
    ILogger<DomainEventService> logger
) : IDomainEventService
{
    private readonly List<IDomainEvent> _pendingEvents = [];

    public async Task PublishAsync<TEvent>(TEvent @event) where TEvent : IDomainEvent
    {
        try
        {
            await mediator.Publish(@event);
            logger.LogInformation("Published event: {EventType}", typeof(TEvent).Name);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error publishing event: {EventType}", typeof(TEvent).Name);
            throw;
        }
    }

    public void Publish<TEvent>(TEvent @event) where TEvent : IDomainEvent
    {
        try
        {
            var task = mediator.Publish(@event);
            task.Wait(); // Blocking call for sync method
            logger.LogInformation("Published event: {EventType}", typeof(TEvent).Name);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error publishing event: {EventType}", typeof(TEvent).Name);
            throw;
        }
    }

    public void AddEvent(IDomainEvent @event)
    {
        _pendingEvents.Add(@event);
        logger.LogDebug("Added pending event: {EventType}", @event.GetType().Name);
    }

    public List<IDomainEvent> GetPendingEvents()
    {
        return _pendingEvents.ToList();
    }

    public void ClearEvents()
    {
        _pendingEvents.Clear();
        logger.LogDebug("Cleared pending events");
    }

    public async Task PublishPendingEventsAsync()
    {
        var eventsToPublish = GetPendingEvents();
        ClearEvents();

        foreach (var @event in eventsToPublish)
        {
            await PublishAsync(@event);
        }
    }
}
