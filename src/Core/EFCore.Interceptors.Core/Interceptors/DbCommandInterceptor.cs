using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using System.Data.Common;

namespace EFCore.Interceptors.Core.Interceptors;

public class DbCommandInterceptor(
    ILogger<DbCommandInterceptor> logger,
    IServiceProvider serviceProvider
) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    public override InterceptionResult<DbCommand> CommandCreating(
        CommandCorrelatedEventData eventData, 
        InterceptionResult<DbCommand> result)
    {
        if (result.HasResult && result.Result != null)
        {
            var command = result.Result;
            
            // Apply query tagging
            ApplyQueryTagging(command);
            
            // Apply query transformation (e.g., hint injection)
            ApplyQueryTransformation(command);
        }

        return base.CommandCreating(eventData, result);
    }

    public override object? ScalarExecuted(
        DbCommand command, 
        CommandExecutedEventData eventData, 
        object result)
    {
        var duration = eventData.Duration;
        LogQueryPerformance(command, duration, "ScalarExecuted");

        return base.ScalarExecuted(command, eventData, result);
    }

    public override ValueTask<object> ScalarExecutedAsync(
        DbCommand command, 
        CommandExecutedEventData eventData, 
        object result, 
        CancellationToken cancellationToken = default)
    {
        var duration = eventData.Duration;
        LogQueryPerformance(command, duration, "ScalarExecutedAsync");

        return base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }

    private void ApplyQueryTagging(DbCommand command)
    {
        try
        {
            var correlationId = GetCorrelationId();
            var userId = GetCurrentUserId();
            
            // Create a comment to append to the SQL command
            var tag = $" /* CorrelationId: {correlationId}, UserId: {userId} */ ";
            
            // Append the tag to the command text
            command.CommandText = tag + command.CommandText;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to apply query tagging");
        }
    }

    private void ApplyQueryTransformation(DbCommand command)
    {
        try
        {
            // Example: Add OPTION (RECOMPILE) hint for specific queries
            // This is a basic example - in real applications you might have more complex logic
            if (ShouldAddRecompileHint(command.CommandText))
            {
                // Add OPTION (RECOMPILE) hint to the end of SELECT statements
                if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                {
                    if (!command.CommandText.Contains("OPTION", StringComparison.OrdinalIgnoreCase))
                    {
                        command.CommandText += " OPTION (RECOMPILE)";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to apply query transformation");
        }
    }

    private bool ShouldAddRecompileHint(string commandText)
    {
        // Example logic: Add hint for queries that contain certain patterns
        // In a real application, this could be based on configuration or more complex rules
        var normalizedText = commandText.ToUpperInvariant();
        
        // Add recompile hint for queries with parameters that might benefit from it
        return commandText.Contains("@") && 
               (normalizedText.Contains("WHERE") || normalizedText.Contains("JOIN"));
    }

    private void LogQueryPerformance(DbCommand command, TimeSpan duration, string operationType)
    {
        if (duration.TotalMilliseconds > 500) // Log queries taking longer than 500ms
        {
            logger.LogWarning(
                "Slow query detected: {OperationType} took {Duration}ms. Command: {CommandText}",
                operationType,
                duration.TotalMilliseconds,
                TruncateCommandText(command.CommandText, 500));
        }
        else
        {
            logger.LogDebug(
                "Query executed: {OperationType} took {Duration}ms. Command: {CommandText}",
                operationType,
                duration.TotalMilliseconds,
                TruncateCommandText(command.CommandText, 200));
        }
    }

    private string TruncateCommandText(string commandText, int maxLength)
    {
        if (string.IsNullOrEmpty(commandText) || commandText.Length <= maxLength)
            return commandText;

        return commandText.Substring(0, maxLength) + "...";
    }

    private string GetCorrelationId()
    {
        try
        {
            var httpContextAccessor = serviceProvider.GetService(typeof(IHttpContextAccessor)) as IHttpContextAccessor;
            if (httpContextAccessor?.HttpContext?.TraceIdentifier != null)
            {
                return httpContextAccessor.HttpContext.TraceIdentifier;
            }
        }
        catch
        {
            // If HttpContext is not available, return a default value
        }

        return Guid.NewGuid().ToString();
    }

    private string? GetCurrentUserId()
    {
        try
        {
            var httpContextAccessor = serviceProvider.GetService(typeof(IHttpContextAccessor)) as IHttpContextAccessor;
            if (httpContextAccessor?.HttpContext?.User?.Identity?.IsAuthenticated == true)
            {
                return httpContextAccessor.HttpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
                       ?? httpContextAccessor.HttpContext.User.Identity.Name;
            }
        }
        catch
        {
            // If HttpContext is not available, return a default value
        }

        return "Anonymous";
    }
}
