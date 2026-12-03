using Microsoft.Extensions.DependencyInjection;
using SmartHire.Application.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

public static class IdentityConfiguration
{
    public static IServiceCollection AddSmartHireIdentity(this IServiceCollection services)
    {
        services.AddIdentityCore<SmartHireUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<SmartHireDbContext>();

        services.AddScoped<DemoDataSeeder>();
        services.AddScoped<AuthPersistence>();
        services.AddScoped<AuthSessions>();
        services.AddScoped<IAuthSessions>(provider => provider.GetRequiredService<AuthSessions>());
        services.AddScoped<IAccountWorkflows, AccountWorkflows>();
        services.AddScoped<IAccountQueries, AccountQueries>();
        return services;
    }
}
