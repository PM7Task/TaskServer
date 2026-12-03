using Microsoft.Extensions.DependencyInjection;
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
        }).AddEntityFrameworkStores<SmartHireDbContext>();

        services.AddScoped<DemoDataSeeder>();
        return services;
    }
}
