using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using System.Text;
using System.Threading.RateLimiting;
using PROJEKTAS.ViewModels.Authentication;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            return RateLimitPartition.GetNoLimiter("ne-api");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: "inventory-api",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    options.AddPolicy("login", context =>
    {
        var ipAddress = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ipAddress,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromSeconds(30),
                QueueLimit = 0
            });
    });
});

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddDbContext<PROJEKTASContext>(options =>
options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

//Token validation parameters
var tokenValidationParameters = new TokenValidationParameters()
{
    ValidateIssuerSigningKey = true,
    IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(builder.Configuration["JWT:Secret"])),
    ValidateIssuer = true,
    ValidIssuer = builder.Configuration["JWT:ValidIssuer"],
    ValidateAudience = true,
    ValidAudience = builder.Configuration["JWT:ValidAudience"],

    ValidateLifetime = true,
    ClockSkew = TimeSpan.Zero
};

builder.Services.AddSingleton(tokenValidationParameters);

//Identity
builder.Services.AddIdentity<User, IdentityRole>()
    .AddEntityFrameworkStores<PROJEKTASContext>()
    .AddDefaultTokenProviders();

//Authentication
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
})

//JWT Bearer
.AddJwtBearer(options =>
{
options.SaveToken = true;
options.RequireHttpsMetadata = false;
    options.TokenValidationParameters = tokenValidationParameters;
});

PROJEKTAS.Services.LithuanianHolidays.Register(builder.Services);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("InventoryClient", policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole("User")
            .RequireAssertion(context =>
                !context.User.IsInRole("Manager") &&
                !context.User.IsInRole("Admin")));
});

// Naudotojo paskyros būsenos ir JWT versijos patikra
builder.Services.AddScoped<PROJEKTAS.Services.InventoryAccessFilter>();

builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options =>
{
    options.Filters.AddService<PROJEKTAS.Services.InventoryAccessFilter>();
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

//ASP.NET Core gal?s pateikti naršyklei HTML failus
app.UseStaticFiles();

app.UseRouting();
app.UseRateLimiter();

//Authentication & Authorization
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

PROJEKTASContext.SeedRoles(app).Wait();

if (args.Length == 2 && (args[0] == "--grant-manager" || args[0] == "--grant-admin"))
{
    var roleName = args[0] == "--grant-admin" ? UserRoles.Admin : UserRoles.Manager;
    if (!app.Environment.IsDevelopment())
    {
        Console.WriteLine("Ši komanda skirta vietinei kurimo aplinkai");
        return;
    }

    using var scope = app.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var user = await userManager.FindByNameAsync(args[1]);

    if (user is null)
    {
        Console.WriteLine("Paskyra tokiu vardu nerasta.");
        return;
    }

    if (await userManager.IsInRoleAsync(user, roleName))
    {
        Console.WriteLine($"Ši paskyra jau turi {roleName} role");
        return;
    }

    var result = await userManager.AddToRoleAsync(user, roleName);

    if (result.Succeeded)
    {
        Console.WriteLine($"Paskyrai {user.UserName} suteikta {roleName} role");
    }
    else
    {
        foreach (var error in result.Errors)
        {
            Console.WriteLine(error.Description);
        }
    }

    return;
}

app.Run();
