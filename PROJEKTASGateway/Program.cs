using System.Globalization;
using System.Threading.RateLimiting;
using Yarp.ReverseProxy.Forwarder;

// Pradinės reikšmės vietinei demonstracijai.
const int LoginPerMinute = 10;
const int OtherApiPerMinute = 60;
const int MaxConcurrentApi = 32;
const string ApiAddress = "https://localhost:7131";

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpForwarder();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Visi API maršrutai dalijasi tuo pačiu lygiagrečių užklausų limitu.
    // Statiniai failai šio limito nenaudoja.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
            return RateLimitPartition.GetNoLimiter("static");

        return RateLimitPartition.GetConcurrencyLimiter("api-in-flight", _ =>
            new ConcurrencyLimiterOptions
            {
                PermitLimit = MaxConcurrentApi,
                QueueLimit = 0
            });
    });

    // Vartai priima užklausas tiesiogiai. Kliento IP imame iš ryšio.
    options.AddPolicy("api", context =>
    {
        var address = context.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true)
            address = address.MapToIPv4();

        var login = IsLogin(context.Request);
        var group = login ? "login" : "api";
        var limit = login ? LoginPerMinute : OtherApiPerMinute;
        var key = group + ":" + (address?.ToString() ?? "unknown");

        return RateLimitPartition.GetFixedWindowLimiter(key, _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    options.OnRejected = async (rejection, ct) =>
    {
        var response = rejection.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers["X-Rate-Limit-Source"] = "gateway";
        response.Headers["Cache-Control"] = "no-store";

        string policy;
        string message;
        if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            response.Headers["Retry-After"] = seconds.ToString(CultureInfo.InvariantCulture);
            policy = IsLogin(rejection.HttpContext.Request) ? "login" : "api";
            message = $"Per daug užklausų. Bandykite dar kartą po {seconds} sek.";
        }
        else
        {
            // Lygiagrečių užklausų ribotuvas nežino, kada atsilaisvins vieta.
            policy = "concurrency";
            message = "Šiuo metu sistema užimta. Netrukus bandykite dar kartą.";
        }

        response.Headers["X-Rate-Limit-Policy"] = policy;
        await response.WriteAsJsonAsync(new { message }, cancellationToken: ct);
    };
});

var app = builder.Build();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();

var forwarderConfig = new ForwarderRequestConfig();
app.MapForwarder("/api/{**path}", ApiAddress, forwarderConfig)
    .RequireRateLimiting("api");

app.MapForwarder("/{**path}", ApiAddress, forwarderConfig);
app.Run();

static bool IsLogin(HttpRequest request) =>
    HttpMethods.IsPost(request.Method) &&
    string.Equals(request.Path.Value?.TrimEnd('/'), "/api/authentication/login-user",
        StringComparison.OrdinalIgnoreCase);
