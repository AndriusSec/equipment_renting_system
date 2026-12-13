using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using PROJEKTAS.Controllers;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.Services;
using PROJEKTAS.ViewModels.Authentication;
using Xunit;

namespace PROJEKTAS.IntegrationTests;

// Viena nauja DB vienam testų klasės paleidimui. Jokios jungties iš pagrindinio projekto.
public sealed class ApiFixture : IAsyncLifetime
{
    private const string Server = @"(localdb)\MSSQLLocalDB";
    private readonly string _name = "PROJEKTAS_Test_" + Guid.NewGuid().ToString("N");
    private TestApp? _app;
    private bool _created;

    public HttpClient Anonymous { get; private set; } = null!;
    public HttpClient ClientA { get; private set; } = null!;
    public HttpClient ClientB { get; private set; } = null!;
    public HttpClient Manager { get; private set; } = null!;
    public HttpClient Admin { get; private set; } = null!;

    private static string Connection(string database) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        TrustServerCertificate = true,
        Pooling = false,
        ConnectTimeout = 30
    }.ConnectionString;

    private DbContextOptions<PROJEKTASContext> Options() =>
        new DbContextOptionsBuilder<PROJEKTASContext>().UseSqlServer(Connection(_name)).Options;

    public async Task InitializeAsync()
    {
        try
        {
            await using var db = new PROJEKTASContext(Options());
            if (!InventoryEvent.IsConfigured(db))
                throw new InvalidOperationException(
                    "6 etapas. PROJEKTASContext turi būti įtrauktas DbSet<InventoryEvent> InventoryEvents.");

            // Vardą sukuria šis kodas. CREATE DATABASE nesėkmės atveju nieko nešaliname.
            await using (var sql = new SqlConnection(Connection("master")))
            {
                await sql.OpenAsync();
                using var create = sql.CreateCommand();
                create.CommandText = $"CREATE DATABASE [{_name}]";
                await create.ExecuteNonQueryAsync();
                _created = true;
            }

            // Pritaikome tik bandomajai DB, kol API dar nepradėjo kurti rolių.
            await db.Database.MigrateAsync();
            _app = new TestApp(Connection(_name), Options());
            Anonymous = NewClient();
            ClientA = await AccountAsync("klientas_test", UserRoles.User);
            ClientB = await AccountAsync("kitas_test", UserRoles.User);
            Manager = await AccountAsync("manageris_test", UserRoles.Manager);
            Admin = await AccountAsync("adminas_test", UserRoles.Admin);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    private HttpClient NewClient() => _app!.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost/"),
        AllowAutoRedirect = false,
        HandleCookies = false
    });

    public async Task<HttpClient> AccountAsync(string name, string role)
    {
        // Laikinas slaptažodis nesaugomas konfigūracijoje ir nespausdinamas.
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)) + "aZ7!";
        var body = new { userName = name, email = name + "@example.test", password };
        using var created = await Anonymous.PostAsJsonAsync("/api/authentication/register-user", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Vieša registracija visada turi suteikti tik User rolę.
        using (var scope = _app!.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await users.FindByNameAsync(name) ?? throw new InvalidOperationException("Paskyra nerasta.");
            Assert.Equal(UserRoles.User, Assert.Single(await users.GetRolesAsync(user)));
            if (role != UserRoles.User)
            {
                Assert.True((await users.RemoveFromRoleAsync(user, UserRoles.User)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            }
        }

        using var login = await Anonymous.PostAsJsonAsync("/api/authentication/login-user",
            new { userName = name, password });
        var result = await ReadAsync(login, HttpStatusCode.OK);
        Assert.Equal(role, Assert.Single(result.GetProperty("roles").EnumerateArray()).GetString());
        var client = NewClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", result.GetProperty("accessToken").GetString());
        return client;
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_app != null)
            {
                var app = _app;
                _app = null;
                await app.DisposeAsync();
            }
        }
        finally
        {
            if (_created)
            {
                await using var db = new PROJEKTASContext(Options());
                var target = new SqlConnectionStringBuilder(db.Database.GetConnectionString()!);
                if (target.DataSource != Server || target.InitialCatalog != _name ||
                    !_name.StartsWith("PROJEKTAS_Test_", StringComparison.Ordinal))
                    throw new InvalidOperationException("Neatitinka laikinos bazės vardas arba serveris.");
                await db.Database.EnsureDeletedAsync();
                _created = false;
            }
        }
    }

    // Vieša valdiklio klasė nurodo API rinkinį. Pagrindinio Program.cs keisti nereikia.
    private sealed class TestApp(string connection, DbContextOptions<PROJEKTASContext> options)
        : WebApplicationFactory<AuthenticationController>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            // JWT raktas reikalingas jau kuriant API, iki builder.Build().
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [HostDefaults.EnvironmentKey] = "Testing",
                    ["TEST_CONTENTROOT_PROJEKTAS"] = AppContext.BaseDirectory,
                    ["ConnectionStrings:DefaultConnection"] = connection,
                    ["JWT:Secret"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                    ["JWT:ValidIssuer"] = "Inventorius.Tests",
                    ["JWT:ValidAudience"] = "Inventorius.Tests.Client"
                }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestServices(services =>
            {
                // Pririšame ir Identity, ir API prie to paties testinio konteksto.
                services.RemoveAll<PROJEKTASContext>();
                services.AddScoped<PROJEKTASContext>(_ => new PROJEKTASContext(options));
                services.AddHttpClient(nameof(LithuanianHolidays))
                    .ConfigurePrimaryHttpMessageHandler(() => new CalendarStub());
            });
        }
    }

    // Aplinkoje nereikia ryšio su švenčių paslauga. Tikra kalendoriaus logika lieka API.
    private sealed class CalendarStub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var year = int.Parse(request.RequestUri!.Segments.Last().TrimEnd('/'));
            var holidays = new[]
            {
                new { date = new DateOnly(year, 12, 24), countryCode = "LT",
                      nationalHoliday = true, holidayTypes = new[] { "Public" } }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(holidays)
            });
        }
    }
}
