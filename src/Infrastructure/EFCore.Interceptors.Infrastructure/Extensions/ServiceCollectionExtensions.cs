using EFCore.Interceptors.Application.Services;
using EFCore.Interceptors.Core.DomainEvents;
using EFCore.Interceptors.Infrastructure.Context;
using EFCore.Interceptors.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EFCore.Interceptors.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddScoped<IUserService, UserService>();

        // Register interceptors
        services.AddInterceptors();

        // Register domain event service
        services.AddScoped<IDomainEventService, DomainEventService>();

        // Register DbContext with interceptors
        services.AddDbContext<ApplicationDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString);
            
            // Get the interceptors from the service provider
            var saveChangesInterceptor = serviceProvider.GetService<Core.Interceptors.SaveChangesInterceptor>();
            var dbCommandInterceptor = serviceProvider.GetService<Core.Interceptors.DbCommandInterceptor>();
            
            if (saveChangesInterceptor != null)
                options.AddInterceptors(saveChangesInterceptor);
                
            if (dbCommandInterceptor != null)
                options.AddInterceptors(dbCommandInterceptor);
        });

        return services;
    }

    private static IServiceCollection AddInterceptors(this IServiceCollection services)
    {
        services.AddScoped<Core.Interceptors.SaveChangesInterceptor>();
        services.AddScoped<Core.Interceptors.DbCommandInterceptor>();
        
        return services;
    }
}
