using EFCore.Interceptors.Core.DomainEvents;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EFCore.Interceptors.Application.EventHandlers;

public class UserUpdatedEventHandler(
    ILogger<UserUpdatedEventHandler> logger
) : INotificationHandler<UserUpdatedEvent>
{
    public async Task Handle(UserUpdatedEvent notification, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling UserUpdatedEvent for user {UserId}", notification.User.Id);

        // Simulate some async work
        await Task.Delay(50, cancellationToken); // This represents some async processing

        logger.LogInformation("UserUpdatedEvent handled successfully for user {UserId}", notification.User.Id);
    }
}
