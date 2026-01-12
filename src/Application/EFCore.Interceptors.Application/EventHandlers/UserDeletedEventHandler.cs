using EFCore.Interceptors.Core.DomainEvents;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EFCore.Interceptors.Application.EventHandlers;

public class UserDeletedEventHandler(
    ILogger<UserDeletedEventHandler> logger
) : INotificationHandler<UserDeletedEvent>
{
    public async Task Handle(UserDeletedEvent notification, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling UserDeletedEvent for user {UserId}", notification.User.Id);

        // Simulate some async work
        await Task.Delay(75, cancellationToken); // This represents some async processing

        logger.LogInformation("UserDeletedEvent handled successfully for user {UserId}", notification.User.Id);
    }
}