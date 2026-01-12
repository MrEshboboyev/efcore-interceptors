using EFCore.Interceptors.Core.Entities;

namespace EFCore.Interceptors.Core.DomainEvents;

public class UserCreatedEvent(User user) : DomainEvent
{
    public User User { get; } = user;
}

public class UserUpdatedEvent(User user) : DomainEvent
{
    public User User { get; } = user;
}

public class UserDeletedEvent(User user) : DomainEvent
{
    public User User { get; } = user;
}
