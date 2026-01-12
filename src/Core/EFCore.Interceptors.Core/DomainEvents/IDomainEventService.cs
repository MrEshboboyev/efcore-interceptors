namespace EFCore.Interceptors.Core.DomainEvents;

public interface IDomainEventService
{
    Task PublishAsync<TEvent>(TEvent @event) where TEvent : IDomainEvent;
    void Publish<TEvent>(TEvent @event) where TEvent : IDomainEvent;
    void AddEvent(IDomainEvent @event);
    List<IDomainEvent> GetPendingEvents();
    void ClearEvents();
    Task PublishPendingEventsAsync();
}
