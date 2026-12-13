using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PROJEKTAS.ViewModels.Authentication;
using Xunit;
using static PROJEKTAS.IntegrationTests.ApiFixture;

namespace PROJEKTAS.IntegrationTests;

public sealed class ReservationTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _api;
    public ReservationTests(ApiFixture api) => _api = api;

    // Kiekvienas bandymas turi savo įrankį. Datos nepriklauso nuo paleidimo dienos.
    private static readonly DateTimeOffset Start = new(DateTime.UtcNow.Year + 1, 2, 10, 9, 0, 0, TimeSpan.Zero);

    private async Task<string> NewTool()
    {
        var number = "T-" + Guid.NewGuid().ToString("N")[..12];
        using var response = await _api.Manager.PostAsJsonAsync("/api/equipment", new
        {
            name = "Testinis įrankis", inventoryNumber = number, description = "Testas", categoryId = 1
        });
        var item = await ReadAsync(response, HttpStatusCode.Created);
        return $"/api/equipment/{item.GetProperty("id").GetInt32()}/reservations";
    }

    private static Task<HttpResponseMessage> Reserve(HttpClient client, string path,
        int from = 0, int until = 60) => client.PostAsJsonAsync(path, new
        {
            startsAt = Start.AddMinutes(from),
            endsAt = Start.AddMinutes(until)
        });

    private static async Task<int> Create(HttpClient client, string path)
    {
        using var response = await Reserve(client, path);
        var receipt = await ReadAsync(response, HttpStatusCode.Created);
        Assert.Equal("Pending", receipt.GetProperty("decision").GetString());
        return receipt.GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement[]> ListAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var json = await ReadAsync(response, HttpStatusCode.OK);
        return json.EnumerateArray().ToArray();
    }

    private static Task<JsonElement[]> Mine(HttpClient client) => ListAsync(client, "/api/reservations/mine");

    private static JsonElement ById(JsonElement[] rows, int id) =>
        Assert.Single(rows, row => row.GetProperty("id").GetInt32() == id);

    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact(DisplayName = "01. Neprisijungus reikia autentifikacijos, o klientas nemato visų rezervacijų")]
    public async Task AccessByRole()
    {
        await Expect(_api.Anonymous.GetAsync("/api/equipment"), HttpStatusCode.Unauthorized);
        await Expect(_api.ClientA.GetAsync("/api/reservations/all"), HttpStatusCode.Forbidden);
        await Expect(_api.ClientA.GetAsync("/api/admin/users"), HttpStatusCode.Forbidden);
        await Expect(_api.Manager.GetAsync("/api/admin/events"), HttpStatusCode.Forbidden);
        await Expect(_api.Admin.GetAsync("/api/admin/events"), HttpStatusCode.OK);
    }

    [Fact(DisplayName = "02. Rezervuoja klientas, sprendimą priima darbuotojas")]
    public async Task ActionsByRole()
    {
        var path = await NewTool();
        await Expect(Reserve(_api.Manager, path), HttpStatusCode.Forbidden);
        await Expect(Reserve(_api.Admin, path), HttpStatusCode.Forbidden);
        var id = await Create(_api.ClientA, path);
        await Expect(_api.ClientA.PostAsync($"/api/reservations/{id}/approve", null), HttpStatusCode.Forbidden);
        Assert.Equal("Pending", ById(await Mine(_api.ClientA), id).GetProperty("decision").GetString());
    }

    [Fact(DisplayName = "03. Patvirtinimą mato klientas, abu veiksmus mato administratorius")]
    public async Task ApprovalAndAudit()
    {
        var path = await NewTool();
        var id = await Create(_api.ClientA, path);
        var all = await ListAsync(_api.Manager, "/api/reservations/all");
        var pending = ById(all, id);
        Assert.Equal("klientas_test", pending.GetProperty("userName").GetString());
        Assert.Equal("Pending", pending.GetProperty("decision").GetString());
        await Expect(_api.Manager.PostAsync($"/api/reservations/{id}/approve", null), HttpStatusCode.NoContent);
        var mine = ById(await Mine(_api.ClientA), id);
        Assert.Equal("Approved", mine.GetProperty("decision").GetString());
        Assert.NotEqual(JsonValueKind.Null, mine.GetProperty("decidedAtUtc").ValueKind);

        var log = await ListAsync(_api.Admin, "/api/admin/events");
        var target = $"Rezervacija #{id}";
        var number = mine.GetProperty("inventoryNumber").GetString();
        Assert.Single(log, e => e.GetProperty("actorName").GetString() == "klientas_test" &&
            e.GetProperty("action").GetString() == "Pateikė prašymą" &&
            e.GetProperty("target").GetString() == $"{target} · {number}");
        Assert.Single(log, e => e.GetProperty("actorName").GetString() == "manageris_test" &&
            e.GetProperty("action").GetString() == "Patvirtino rezervaciją" &&
            e.GetProperty("target").GetString() == target);
    }

    [Fact(DisplayName = "04. Persidengiantys laikai grąžina 409 ir aiškų pranešimą")]
    public async Task OverlappingTimesConflict()
    {
        var path = await NewTool();
        await Create(_api.ClientA, path);
        using var response = await Reserve(_api.ClientB, path, 30, 90);
        var error = await ReadAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("Šiuo laiku įranga jau rezervuota.", error.GetProperty("message").GetString());
        Assert.Single(await ListAsync(_api.ClientB, path));
    }

    [Fact(DisplayName = "05. Pakartotas to paties kliento prašymas nesukuria dublikato")]
    public async Task DuplicateRequest()
    {
        var path = await NewTool();
        var id = await Create(_api.ClientA, path);
        using var repeated = await Reserve(_api.ClientA, path);
        var same = await ReadAsync(repeated, HttpStatusCode.OK);
        Assert.Equal(id, same.GetProperty("id").GetInt32());
        Assert.Single(await ListAsync(_api.ClientA, path));
    }

    [Fact(DisplayName = "06. Kita rezervacija gali prasidėti lygiai tada, kai baigiasi pirmoji")]
    public async Task AdjacentTimes()
    {
        var path = await NewTool();
        await Create(_api.ClientA, path);
        await Expect(Reserve(_api.ClientB, path, 60, 120), HttpStatusCode.Created);
        Assert.Collection(await ListAsync(_api.ClientA, path),
            first => Assert.True(first.GetProperty("isMine").GetBoolean()),
            second => Assert.False(second.GetProperty("isMine").GetBoolean()));
    }

    [Fact(DisplayName = "07. Kitas klientas nemato svetimo prašymo savo istorijoje ir negali jo atšaukti")]
    public async Task Ownership()
    {
        var path = await NewTool();
        var id = await Create(_api.ClientA, path);
        Assert.DoesNotContain(await Mine(_api.ClientB), row => row.GetProperty("id").GetInt32() == id);
        await Expect(_api.ClientB.DeleteAsync($"{path}/{id}"), HttpStatusCode.NotFound);
        Assert.Single(await ListAsync(_api.ClientA, path));
    }

    [Fact(DisplayName = "08. Atšaukus rezervacija išlieka istorijoje, o laikas atsilaisvina")]
    public async Task CancellationKeepsHistory()
    {
        var path = await NewTool();
        var id = await Create(_api.ClientA, path);
        await Expect(_api.ClientA.DeleteAsync($"{path}/{id}"), HttpStatusCode.NoContent);
        var old = ById(await Mine(_api.ClientA), id);
        Assert.NotEqual(JsonValueKind.Null, old.GetProperty("cancelledAtUtc").ValueKind);
        Assert.NotEqual(id, await Create(_api.ClientB, path));
    }

    [Fact(DisplayName = "09. Atmetimas atlaisvina laiką, priimto sprendimo negalima perrašyti")]
    public async Task RejectionIsFinal()
    {
        var path = await NewTool();
        var id = await Create(_api.ClientA, path);
        await Expect(_api.Manager.PostAsync($"/api/reservations/{id}/reject", null), HttpStatusCode.NoContent);
        await Expect(_api.Admin.PostAsync($"/api/reservations/{id}/approve", null), HttpStatusCode.Conflict);
        Assert.Equal("Rejected", ById(await Mine(_api.ClientA), id).GetProperty("decision").GetString());
        Assert.NotEqual(id, await Create(_api.ClientB, path));
    }

    [Fact(DisplayName = "10. Praėjusi pradžia ir netinkama pabaiga grąžina 400")]
    public async Task InvalidPeriods()
    {
        var path = await NewTool();
        var past = DateTimeOffset.UtcNow.AddDays(-2);
        await Expect(_api.ClientA.PostAsJsonAsync(path, new { startsAt = past, endsAt = past.AddHours(1) }),
            HttpStatusCode.BadRequest);
        await Expect(Reserve(_api.ClientA, path, 60, 60), HttpStatusCode.BadRequest);
        await Expect(Reserve(_api.ClientA, path, 60, 0), HttpStatusCode.BadRequest);
        Assert.Empty(await ListAsync(_api.ClientA, path));
    }

    [Fact(DisplayName = "11. Šventinę dieną atsiėmimas atmetamas")]
    public async Task Holiday()
    {
        var path = await NewTool();
        var start = new DateTimeOffset(Start.Year, 12, 24, 9, 0, 0, TimeSpan.Zero);
        using var response = await _api.ClientA.PostAsJsonAsync(path, new { startsAt = start, endsAt = start.AddHours(1) });
        var error = await ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("šventinė diena", error.GetProperty("message").GetString()!);
        Assert.Equal("nager", Assert.Single(response.Headers.GetValues("X-Holiday-Source")));
        Assert.Empty(await ListAsync(_api.ClientA, path));
    }

    [Fact(DisplayName = "12. Du vienu metu pateikti prašymai užima tik vieną vietą")]
    public async Task ConcurrentRequests()
    {
        var path = await NewTool();
        var responses = await Task.WhenAll(Reserve(_api.ClientA, path), Reserve(_api.ClientB, path));
        try
        {
            Assert.Equal(new[] { 201, 409 }, responses.Select(r => (int)r.StatusCode).OrderBy(n => n).ToArray());
            Assert.Single(await ListAsync(_api.Admin, path));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact(DisplayName = "13. Užblokavus paskyrą jos senoji sesija nebegalioja ir po atblokavimo")]
    public async Task RevokedSession()
    {
        const string name = "sesija_test";
        using var client = await _api.AccountAsync(name, UserRoles.User);
        await Expect(client.GetAsync("/api/equipment"), HttpStatusCode.OK);
        foreach (var locked in new[] { true, false })
        {
            var users = await ListAsync(_api.Admin, "/api/admin/users");
            var user = Assert.Single(users, u => u.GetProperty("userName").GetString() == name);
            var id = user.GetProperty("id").GetString();
            var version = user.GetProperty("version").GetString();
            await Expect(_api.Admin.PatchAsJsonAsync($"/api/admin/users/{id}", new { version, locked }),
                HttpStatusCode.NoContent);
            await Expect(client.GetAsync("/api/equipment"), HttpStatusCode.Unauthorized);
        }
    }
}
