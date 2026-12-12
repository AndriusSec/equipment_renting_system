using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Services;

public static class InventorySetup
{
    public const string ClientOnly = "InventoryClient";

    public static IServiceCollection AddInventoryFeatures(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ClientOnly, policy => policy.RequireAuthenticatedUser()
                .RequireRole(UserRoles.User)
                .RequireAssertion(ctx => !ctx.User.IsInRole(UserRoles.Admin) &&
                                         !ctx.User.IsInRole(UserRoles.Manager)));
        });
        services.Configure<IdentityOptions>(options =>
        {
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        });
        services.AddMemoryCache();
        services.AddHttpClient(nameof(LithuanianHolidays), client =>
        {
            client.BaseAddress = new Uri("https://nagerholidays.com/");
            client.Timeout = TimeSpan.FromSeconds(4);
            client.MaxResponseContentBufferSize = 512 * 1024;
        });
        services.AddSingleton<LithuanianHolidays>();
        services.AddScoped<InventoryAccessFilter>();
        services.Configure<MvcOptions>(options => options.Filters.AddService<InventoryAccessFilter>());
        return services;
    }
}
