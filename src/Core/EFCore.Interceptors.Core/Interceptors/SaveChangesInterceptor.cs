using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Core.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using System.Security.Claims;

namespace EFCore.Interceptors.Core.Interceptors;

public class SaveChangesInterceptor(
    ILogger<SaveChangesInterceptor> logger, 
    IServiceProvider serviceProvider
) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, 
        InterceptionResult<int> result)
    {
        try
        {
            ProcessAuditing(eventData.Context);
            ProcessSoftDeletes(eventData.Context);
            ProcessDomainEvents(eventData.Context);

            return base.SavingChanges(eventData, result);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error occurred while saving changes");
            throw;
        }
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, 
        InterceptionResult<int> result, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            ProcessAuditing(eventData.Context);
            ProcessSoftDeletes(eventData.Context);
            ProcessDomainEvents(eventData.Context);

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error occurred while saving changes asynchronously");
            throw;
        }
    }

    private void ProcessAuditing(DbContext context)
    {
        var currentUser = GetCurrentUserId();
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified);

        foreach (var entry in entries)
        {
            if (entry.Entity is IAuditable auditableEntity)
            {
                if (entry.State == EntityState.Added)
                {
                    auditableEntity.CreatedAt = DateTime.UtcNow;
                    auditableEntity.CreatedBy = currentUser;
                }
                else if (entry.State == EntityState.Modified)
                {
                    auditableEntity.LastModifiedAt = DateTime.UtcNow;
                    auditableEntity.LastModifiedBy = currentUser;
                    
                    // Don't update Created properties when modifying
                    entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                    entry.Property(nameof(IAuditable.CreatedBy)).IsModified = false;
                }
            }
        }
    }

    private void ProcessSoftDeletes(DbContext context)
    {
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Deleted && e.Entity is ISoftDeletable);

        foreach (var entry in entries)
        {
            if (entry.Entity is ISoftDeletable softDeletable)
            {
                var currentUser = GetCurrentUserId();
                
                // Change the state to Modified to update instead of delete
                entry.State = EntityState.Modified;
                
                // Set soft delete properties
                softDeletable.IsDeleted = true;
                softDeletable.DeletedAt = DateTime.UtcNow;
                softDeletable.DeletedBy = currentUser;
            }
        }
    }

    private void ProcessDomainEvents(DbContext context)
    {
        var entries = context.ChangeTracker.Entries<ISoftDeletable>()
            .Where(e => e.State == EntityState.Modified && e.OriginalValues[nameof(ISoftDeletable.IsDeleted)].Equals(false) && e.CurrentValues[nameof(ISoftDeletable.IsDeleted)].Equals(true));

        foreach (var entry in entries)
        {
            if (entry.Entity is User user)
            {
                var domainEventService = serviceProvider.GetService(typeof(IDomainEventService)) as IDomainEventService;
                if (domainEventService != null)
                {
                    domainEventService.AddEvent(new UserDeletedEvent(user));
                }
            }
        }

        // Handle newly created entities
        var addedEntries = context.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added);

        foreach (var entry in addedEntries)
        {
            if (entry.Entity is User user)
            {
                var domainEventService = serviceProvider.GetService(typeof(IDomainEventService)) as IDomainEventService;
                if (domainEventService != null)
                {
                    domainEventService.AddEvent(new UserCreatedEvent(user));
                }
            }
        }

        // Handle modified entities
        var modifiedEntries = context.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Modified);

        foreach (var entry in modifiedEntries)
        {
            if (entry.Entity is User user)
            {
                var domainEventService = serviceProvider.GetService(typeof(IDomainEventService)) as IDomainEventService;
                if (domainEventService != null)
                {
                    domainEventService.AddEvent(new UserUpdatedEvent(user));
                }
            }
        }
    }

    private string? GetCurrentUserId()
    {
        // In a real application, you would get this from the current user context
        // For demonstration purposes, we'll use a placeholder
        try
        {
            var httpContextAccessor = serviceProvider.GetService(typeof(IHttpContextAccessor)) as IHttpContextAccessor;
            if (httpContextAccessor?.HttpContext?.User?.Identity?.IsAuthenticated == true)
            {
                return httpContextAccessor.HttpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value 
                       ?? httpContextAccessor.HttpContext.User.Identity.Name;
            }
        }
        catch
        {
            // If HttpContext is not available, return a default value
        }

        return "System"; // Default fallback
    }
}
