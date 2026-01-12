using EFCore.Interceptors.Core.DomainEvents;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EFCore.Interceptors.Application.EventHandlers;

public class UserCreatedEventHandler(
    ILogger<UserCreatedEventHandler> logger
) : INotificationHandler<UserCreatedEvent>
{
    public async Task Handle(UserCreatedEvent notification, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling UserCreatedEvent for user {UserId} with email {Email}", 
            notification.User.Id, notification.User.Email);

        // Simulate some async work
        await Task.Delay(100, cancellationToken); // This represents some async processing

        logger.LogInformation("UserCreatedEvent handled successfully for user {UserId}", notification.User.Id);
    }
}
