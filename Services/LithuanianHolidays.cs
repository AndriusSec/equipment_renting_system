using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace PROJEKTAS.Services;

public sealed class LithuanianHolidays
{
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
    private sealed record Calendar(HashSet<DateOnly>? Days);

    public static DateOnly PickupDate(DateTimeOffset start) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, Vilnius).DateTime);

    // null reiškia, kad šių metų kalendoriaus patikrinti nepavyko.
    public async Task<bool?> IsClosedAsync(DateOnly date, CancellationToken ct)
    {
        // Motinos ir Tėvo dienos ne visada įtrauktos į paslaugos kalendorių.
        if ((date.Month == 5 || date.Month == 6) && date.Day <= 7 && date.DayOfWeek == DayOfWeek.Sunday)
            return true;
        var key = $"inventory-holidays-LT-{date.Year}";
        if (_cache.TryGetValue(key, out Calendar? cached)) return cached?.Days?.Contains(date);

        await _download.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out cached)) return cached?.Days?.Contains(date);
            var days = await FetchAsync(date.Year, ct);
            var ttl = days == null ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(24);
            days ??= OfflineCalendar(date.Year);
            _cache.Set(key, new Calendar(days), ttl);
            return days?.Contains(date);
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
