using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PROJEKTAS.Services;

public sealed class LithuanianHolidays
{
    public static void Register(IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddHttpClient(nameof(LithuanianHolidays), client =>
        {
            client.BaseAddress = new Uri("https://nagerholidays.com/");
            client.Timeout = TimeSpan.FromSeconds(4);
            client.MaxResponseContentBufferSize = 512 * 1024;
        });
        services.AddSingleton<LithuanianHolidays>();
    }

    private static readonly TimeZoneInfo Vilnius = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "FLE Standard Time" : "Europe/Vilnius");
    private readonly IMemoryCache _cache;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<LithuanianHolidays> _logger;
    private readonly SemaphoreSlim _download = new(1, 1);

    public LithuanianHolidays(IMemoryCache cache, IHttpClientFactory http, ILogger<LithuanianHolidays> logger)
    {
        _cache = cache;
        _http = http;
        _logger = logger;
    }

    private sealed record Holiday(DateOnly Date, string CountryCode, bool NationalHoliday, string[]? HolidayTypes);
    private sealed record Calendar(HashSet<DateOnly>? Days, string Source);
    public sealed record PickupCheck(bool? Closed, string Source);

    public static DateOnly PickupDate(DateTimeOffset start) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, Vilnius).DateTime);

    // Closed == null reiškia, kad šių metų kalendorius neprieinamas.
    public async Task<PickupCheck> CheckPickupAsync(DateOnly date, CancellationToken ct)
    {
        // Motinos ir Tėvo dienos ne visada įtrauktos į paslaugos kalendorių.
        if ((date.Month == 5 || date.Month == 6) && date.Day <= 7 && date.DayOfWeek == DayOfWeek.Sunday)
            return new PickupCheck(true, "local");

        var key = $"inventory-holidays-LT-{date.Year}";
        if (_cache.TryGetValue(key, out Calendar? cached) && cached != null)
            return new PickupCheck(cached.Days?.Contains(date), cached.Source);

        await _download.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out cached) && cached != null)
                return new PickupCheck(cached.Days?.Contains(date), cached.Source);

            var remote = await FetchAsync(date.Year, ct);
            var days = remote ?? OfflineCalendar(date.Year);
            var source = remote != null ? "nager" : days != null ? "fallback" : "unavailable";
            var ttl = remote == null ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(24);
            _cache.Set(key, new Calendar(days, source), ttl);
            return new PickupCheck(days?.Contains(date), source);
        }
        finally
        {
            _download.Release();
        }
    }

    // Atsarginės datos iš https://nagerholidays.com/publicholiday/lithuania/{metai}
    private static HashSet<DateOnly>? OfflineCalendar(int year)
    {
        DateOnly? easter = year switch
        {
            2026 => new DateOnly(2026, 4, 5),
            2027 => new DateOnly(2027, 3, 28),
            2028 => new DateOnly(2028, 4, 16),
            _ => null
        };
        if (!easter.HasValue) return null;
        return new HashSet<DateOnly>
        {
            new(year, 1, 1), new(year, 2, 16), new(year, 3, 11),
            easter.Value, easter.Value.AddDays(1), new(year, 5, 1),
            new(year, 6, 24), new(year, 7, 6), new(year, 8, 15),
            new(year, 11, 1), new(year, 11, 2), new(year, 12, 24),
            new(year, 12, 25), new(year, 12, 26)
        };
    }

    private async Task<HashSet<DateOnly>?> FetchAsync(int year, CancellationToken ct)
    {
        using var client = _http.CreateClient(nameof(LithuanianHolidays));
        try
        {
            using var response = await client.GetAsync($"api/v4/Holidays/LT/{year}", ct);
            response.EnsureSuccessStatusCode();
            var items = await response.Content.ReadFromJsonAsync<Holiday[]>(cancellationToken: ct);
            var dates = items?.Where(h => h != null && h.CountryCode == "LT" && h.Date.Year == year &&
                    h.NationalHoliday && h.HolidayTypes?.Contains("Public", StringComparer.OrdinalIgnoreCase) == true)
                .Select(h => h.Date).ToHashSet();
            if (dates is { Count: > 0 }) return dates;
            _logger.LogWarning("Kalendoriuje nėra LT švenčių ({Year}).", year);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Nepavyko laiku gauti LT švenčių ({Year}).", year);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Nepavyko gauti LT švenčių ({Year}).", year);
        }
        return null;
    }
}
