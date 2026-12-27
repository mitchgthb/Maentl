using System.Net;
using System.Net.Http.Json;
using BL.Suggestions;

namespace Maentl.Tests.Integration;

/// <summary>Charge bases and prices that start on a date, against the real API and database.</summary>
public sealed class ServicePriceTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Today = FirmClock.Today;

    private sealed record PriceBody(Guid Id, DateOnly ValidFrom, int StandardMinutes, decimal? HourlyRate, decimal? FixedFee);
    private sealed record ServiceBody(Guid Id, string Name, string ChargeBasis, int StandardMinutes, decimal? HourlyRate, decimal? FixedFee, PriceBody[] Prices);
    private sealed record DossierBody(Guid Id);
    private sealed record EntryBody(Guid Id, int ActualMinutes, decimal? ChargedAmount, string Status);

    private static async Task<T> OkAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private static async Task<ServiceBody> ServiceAsync(HttpClient partner, string name, string basis, int minutes, decimal? rate, decimal? fee) =>
        await OkAsync<ServiceBody>(await partner.PostAsJsonAsync("/api/service-types",
            new { name, standardMinutes = minutes, chargeBasis = basis, hourlyRate = rate, fixedFee = fee }, Ct));

    private Task<HttpResponseMessage> DossierAsync(HttpClient partner, Guid service, string basis) =>
        partner.PostAsJsonAsync("/api/dossiers",
            new { clientId = app.ClientAId, serviceTypeId = service, taxYear = 2026, chargeBasis = basis, status = "InProgress" }, Ct);

    private static object Entry(Guid dossier, DateOnly day, int minutes, string basis) =>
        new { dossierId = dossier, workDate = day, actualMinutes = minutes, chargeBasis = basis, isBillable = true };

    private static async Task<EntryBody> LogAsync(HttpClient client, Guid dossier, DateOnly day, int minutes, string basis) =>
        await OkAsync<EntryBody>(await client.PostAsJsonAsync("/api/time-entries", Entry(dossier, day, minutes, basis), Ct));

    private static Task<HttpResponseMessage> SetPriceAsync(HttpClient partner, Guid service, DateOnly from, int minutes, decimal? rate, decimal? fee) =>
        partner.PutAsJsonAsync($"/api/service-types/{service}/prices/{from:yyyy-MM-dd}", new { standardMinutes = minutes, hourlyRate = rate, fixedFee = fee }, Ct);

    [Fact]
    public async Task Every_basis_is_charged_and_the_minutes_stay_the_truth()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var service = await ServiceAsync(paula, "Bespreking", "StandardPlusExtra", 30, 125, 75);
        var dossier = (await OkAsync<DossierBody>(await DossierAsync(paula, service.Id, "StandardPlusExtra"))).Id;

        foreach (var (basis, amount) in new[]
                 { ("Hourly", 93.75m), ("Standard", 75m), ("AtLeastStandard", 93.75m), ("StandardPlusExtra", 106.25m), ("Included", 0m) })
        {
            var entry = await LogAsync(alice, dossier, Today, 45, basis);
            Assert.Equal((45, amount), (entry.ActualMinutes, entry.ChargedAmount));
            var confirmed = await OkAsync<EntryBody>(await alice.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct));
            Assert.Equal((45, amount), (confirmed.ActualMinutes, confirmed.ChargedAmount));
        }
    }

    [Fact]
    public async Task A_new_price_counts_from_its_date_and_never_changes_a_confirmed_amount()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var service = await ServiceAsync(paula, "Advies", "Hourly", 60, 120, null);
        var dossier = (await OkAsync<DossierBody>(await DossierAsync(paula, service.Id, "Hourly"))).Id;
        var from = Today.AddDays(-3);

        var confirmed = await LogAsync(alice, dossier, from, 60, "Hourly");
        await OkAsync<EntryBody>(await alice.PostAsync($"/api/time-entries/{confirmed.Id}/confirm", null, Ct));
        var draft = await LogAsync(alice, dossier, from, 60, "Hourly");
        var before = await LogAsync(alice, dossier, from.AddDays(-1), 60, "Hourly");

        var changed = await OkAsync<ServiceBody>(await SetPriceAsync(paula, service.Id, from, 60, 150, null));
        Assert.Equal(150m, changed.HourlyRate);
        Assert.Equal([120m, 150m], changed.Prices.Select(p => p.HourlyRate!.Value));

        async Task<EntryBody> Get(Guid id) => (await alice.GetFromJsonAsync<EntryBody>($"/api/time-entries/{id}", Ct))!;
        Assert.Equal(120m, (await Get(confirmed.Id)).ChargedAmount); // final
        Assert.Equal(150m, (await Get(draft.Id)).ChargedAmount);     // shown as it will be charged...
        Assert.Equal(120m, (await Get(before.Id)).ChargedAmount);    // ...the day before the change at the old price
        // ...and confirmed so.
        await OkAsync<EntryBody>(await alice.PostAsync($"/api/time-entries/{draft.Id}/confirm", null, Ct));
        Assert.Equal(150m, await app.ScalarAsync<decimal>($"SELECT \"ChargedAmount\" FROM \"TimeEntries\" WHERE \"Id\" = '{draft.Id}'"));

        // Once more for the same date corrects it: no second price.
        changed = await OkAsync<ServiceBody>(await SetPriceAsync(paula, service.Id, from, 60, 155, null));
        Assert.Equal([120m, 155m], changed.Prices.Select(p => p.HourlyRate!.Value));
        Assert.Equal(150m, (await Get(draft.Id)).ChargedAmount);
        Assert.Equal(3L, await app.ScalarAsync<long>(
            $"SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" = 'ServicePrice' AND \"EntityId\" IN ('{changed.Prices[0].Id}', '{changed.Prices[1].Id}')"));
    }

    [Fact]
    public async Task A_returned_entry_confirmed_as_it_is_keeps_its_amount()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var bob = await app.SignInAsync(TestApp.BobA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var service = await ServiceAsync(paula, "Bezwaar", "Hourly", 60, 100, null);
        var dossier = (await OkAsync<DossierBody>(await DossierAsync(paula, service.Id, "Hourly"))).Id;
        var entry = await LogAsync(alice, dossier, Today, 60, "Hourly");
        await OkAsync<EntryBody>(await alice.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct));
        (await bob.PostAsJsonAsync("/api/time-entries/return", new { ids = new[] { entry.Id }, note = "Klopt dit?" }, Ct)).EnsureSuccessStatusCode();
        await OkAsync<ServiceBody>(await SetPriceAsync(paula, service.Id, Today, 60, 200, null));

        Assert.Equal(100m, (await OkAsync<EntryBody>(await alice.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct))).ChargedAmount);
    }

    [Fact]
    public async Task A_planned_price_waits_and_can_be_taken_back_a_started_one_cannot()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var service = await ServiceAsync(paula, "Loonadministratie", "Hourly", 60, 100, null);
        var next = Today.AddDays(30);
        var planned = await OkAsync<ServiceBody>(await SetPriceAsync(paula, service.Id, next, 60, 110, null));
        Assert.Equal((100m, 2), (planned.HourlyRate, planned.Prices.Length));

        var back = await OkAsync<ServiceBody>(await paula.DeleteAsync($"/api/service-types/{service.Id}/prices/{next:yyyy-MM-dd}", Ct));
        Assert.Single(back.Prices);
        Assert.Equal(HttpStatusCode.NotFound, (await paula.DeleteAsync($"/api/service-types/{service.Id}/prices/{next:yyyy-MM-dd}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await paula.DeleteAsync($"/api/service-types/{service.Id}/prices/2000-01-01", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_price_must_have_what_the_basis_needs()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        foreach (var basis in new[] { "Hourly", "AtLeastStandard", "StandardPlusExtra" })
            Assert.Equal(HttpStatusCode.BadRequest, (await paula.PostAsJsonAsync("/api/service-types",
                new { name = "Zonder tarief", standardMinutes = 30, chargeBasis = basis, fixedFee = 75m }, Ct)).StatusCode);

        // A fee alone is enough for a standard fee, but not for a dossier or a service that needs the rate.
        var service = await ServiceAsync(paula, "Alleen vast", "Standard", 30, null, 75);
        Assert.Equal(HttpStatusCode.BadRequest, (await DossierAsync(paula, service.Id, "StandardPlusExtra")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await paula.PutAsJsonAsync($"/api/service-types/{service.Id}", new { name = "Alleen vast", chargeBasis = "Hourly", isActive = true }, Ct)).StatusCode);

        // With a rate the dossier may use it; from then on the rate cannot be left out again.
        await OkAsync<ServiceBody>(await SetPriceAsync(paula, service.Id, Today, 30, 125, 75));
        await OkAsync<DossierBody>(await DossierAsync(paula, service.Id, "StandardPlusExtra"));
        Assert.Equal(HttpStatusCode.BadRequest, (await SetPriceAsync(paula, service.Id, Today.AddDays(10), 30, null, 80)).StatusCode);

        // The shape rules hold here too, and internal categories have no price.
        Assert.Equal(HttpStatusCode.BadRequest, (await SetPriceAsync(paula, service.Id, new DateOnly(1999, 12, 31), 30, 125, 75)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetPriceAsync(paula, service.Id, Today, 0, 125, 75)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetPriceAsync(paula, service.Id, Today, 30, 12.345m, 75)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetPriceAsync(paula, app.InternalCategoryAId, Today, 30, 125, null)).StatusCode);
    }

    [Fact]
    public async Task Prices_of_another_firm_do_not_exist()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        Assert.Equal(HttpStatusCode.NotFound, (await SetPriceAsync(paula, app.ServiceTypeBId, Today, 30, 1, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await paula.DeleteAsync($"/api/service-types/{app.ServiceTypeBId}/prices/2000-01-01", Ct)).StatusCode);
        Assert.Equal(300m, await app.ScalarAsync<decimal>($"SELECT \"FixedFee\" FROM \"ServicePrices\" WHERE \"ServiceTypeId\" = '{app.ServiceTypeBId}'"));
        Assert.DoesNotContain((await paula.GetFromJsonAsync<ServiceBody[]>("/api/service-types?includeInactive=true", Ct))!, s => s.Id == app.ServiceTypeBId);
    }
}
