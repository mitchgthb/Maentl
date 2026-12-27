using System.Net;
using System.Net.Http.Json;
using BL.Suggestions;

namespace Maentl.Tests.Integration;

/// <summary>A standard fee once per dossier, whoever worked on it, against the real API and database.</summary>
public sealed class DossierFeeTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Today = FirmClock.Today;

    private sealed record IdBody(Guid Id);
    private sealed record EntryBody(Guid Id, decimal? ChargedAmount, bool FeeAlreadyCharged, string Status);

    private static async Task<T> OkAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<(Guid Service, Guid Dossier)> DossierAsync(HttpClient partner, string name, string basis, bool once)
    {
        var service = (await OkAsync<IdBody>(await partner.PostAsJsonAsync("/api/service-types",
            new { name, standardMinutes = 30, chargeBasis = basis, hourlyRate = 125m, fixedFee = 75m, feeOncePerDossier = once }, Ct))).Id;
        var dossier = (await OkAsync<IdBody>(await partner.PostAsJsonAsync("/api/dossiers",
            new { clientId = app.ClientAId, serviceTypeId = service, taxYear = 2026, chargeBasis = basis, status = "InProgress" }, Ct))).Id;
        return (service, dossier);
    }

    private static object Body(Guid dossier, int minutes, string basis) =>
        new { dossierId = dossier, workDate = Today, actualMinutes = minutes, chargeBasis = basis, isBillable = true };

    private static async Task<EntryBody> DraftAsync(HttpClient client, Guid dossier, int minutes, string basis) =>
        await OkAsync<EntryBody>(await client.PostAsJsonAsync("/api/time-entries", Body(dossier, minutes, basis), Ct));

    private static async Task<EntryBody> ConfirmAsync(HttpClient client, Guid id) =>
        await OkAsync<EntryBody>(await client.PostAsync($"/api/time-entries/{id}/confirm", null, Ct));

    private static async Task<EntryBody> BookAsync(HttpClient client, Guid dossier, int minutes, string basis) =>
        await ConfirmAsync(client, (await DraftAsync(client, dossier, minutes, basis)).Id);

    [Fact]
    public async Task The_fee_is_charged_once_whoever_does_the_work_and_per_entry_without_the_setting()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var sam = await app.SignInAsync(TestApp.SamA);

        var (_, tax) = await DossierAsync(paula, "Aangifte", "Standard", once: true);
        Assert.Equal((75m, false), Charged(await BookAsync(alice, tax, 90, "Standard")));
        Assert.Equal((0m, true), Charged(await BookAsync(sam, tax, 60, "Standard"))); // a colleague, who cannot see Alice's time
        Assert.Equal((0m, true), Charged(await BookAsync(alice, tax, 30, "Standard")));

        var (_, meeting) = await DossierAsync(paula, "Overleg", "StandardPlusExtra", once: true);
        Assert.Equal(75m, (await BookAsync(alice, meeting, 20, "StandardPlusExtra")).ChargedAmount);
        Assert.Equal(31.25m, (await BookAsync(sam, meeting, 25, "StandardPlusExtra")).ChargedAmount); // 15 of the 25 minutes are extra

        var (service, mail) = await DossierAsync(paula, "Mail", "Standard", once: false);
        Assert.Equal(75m, (await BookAsync(alice, mail, 5, "Standard")).ChargedAmount);
        Assert.Equal((75m, false), Charged(await BookAsync(alice, mail, 5, "Standard")));

        // Switched on later, what was charged before counts.
        (await paula.PutAsJsonAsync($"/api/service-types/{service}", new { name = "Mail", chargeBasis = "Standard", isActive = true, feeOncePerDossier = true }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal((0m, true), Charged(await BookAsync(alice, mail, 5, "Standard")));

        // Hourly and unbilled work on the same dossier leave the fee alone.
        var (_, mixed) = await DossierAsync(paula, "Gemengd", "Standard", once: true);
        Assert.Equal(125m, (await BookAsync(alice, mixed, 60, "Hourly")).ChargedAmount);
        await OkAsync<EntryBody>(await alice.PostAsJsonAsync("/api/time-entries",
            new { dossierId = mixed, workDate = Today, actualMinutes = 60, chargeBasis = "Standard", isBillable = false }, Ct));
        Assert.Equal(75m, (await BookAsync(alice, mixed, 60, "Standard")).ChargedAmount);
    }

    private static (decimal?, bool) Charged(EntryBody e) => (e.ChargedAmount, e.FeeAlreadyCharged);

    [Fact]
    public async Task Drafts_together_show_the_fee_once()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var (_, dossier) = await DossierAsync(paula, "Concepten", "Standard", once: true);
        var ids = new[] { (await DraftAsync(alice, dossier, 10, "Standard")).Id, (await DraftAsync(alice, dossier, 10, "Standard")).Id };
        var list = (await alice.GetFromJsonAsync<EntryBody[]>($"/api/time-entries?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}", Ct))!
            .Where(e => ids.Contains(e.Id)).ToList();
        Assert.Equal([75m, 0m], list.Select(e => e.ChargedAmount!.Value));

        // Confirmed in the other order the fee goes to the one confirmed first.
        Assert.Equal(75m, (await ConfirmAsync(alice, ids[1])).ChargedAmount);
        Assert.Equal(0m, (await ConfirmAsync(alice, ids[0])).ChargedAmount);
    }

    [Fact]
    public async Task Two_people_confirming_at_the_same_moment_do_not_both_get_the_fee()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        var sam = await app.SignInAsync(TestApp.SamA);
        var (_, dossier) = await DossierAsync(paula, "Tegelijk", "Standard", once: true);
        var drafts = new List<(HttpClient Client, Guid Id)>();
        for (var i = 0; i < 4; i++)
            foreach (var client in new[] { alice, sam }) drafts.Add((client, (await DraftAsync(client, dossier, 10, "Standard")).Id));

        var confirmed = await Task.WhenAll(drafts.Select(d => ConfirmAsync(d.Client, d.Id)));
        Assert.Equal(75m, confirmed.Sum(e => e.ChargedAmount));
        Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"FeeUses\" WHERE \"DossierId\" = '{dossier}' AND \"HasFee\""));
    }

    [Fact]
    public async Task A_returned_entry_keeps_the_fee_until_it_is_changed_or_deleted()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var bob = await app.SignInAsync(TestApp.BobA);
        var alice = await app.SignInAsync(TestApp.AliceA);
        async Task ReturnAsync(Guid id) =>
            (await bob.PostAsJsonAsync("/api/time-entries/return", new { ids = new[] { id }, note = "Klopt dit?" }, Ct)).EnsureSuccessStatusCode();
        var (_, dossier) = await DossierAsync(paula, "Retour", "Standard", once: true);

        var first = await BookAsync(alice, dossier, 10, "Standard");
        await ReturnAsync(first.Id);
        Assert.Equal(75m, (await ConfirmAsync(alice, first.Id)).ChargedAmount); // as it was
        Assert.Equal(0m, (await BookAsync(alice, dossier, 10, "Standard")).ChargedAmount);

        // Changed: a draft again. It still shows the fee, and gets it when nobody confirmed before.
        await ReturnAsync(first.Id);
        var edited = await OkAsync<EntryBody>(await alice.PutAsJsonAsync($"/api/time-entries/{first.Id}", Body(dossier, 15, "Standard"), Ct));
        Assert.Equal((75m, false), Charged(edited));
        Assert.Equal(75m, (await ConfirmAsync(alice, first.Id)).ChargedAmount);

        // Deleted: the next entry gets it.
        await ReturnAsync(first.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/time-entries/{first.Id}", Ct)).StatusCode);
        Assert.Equal((75m, false), Charged(await BookAsync(alice, dossier, 10, "Standard")));
    }

    [Fact]
    public async Task The_record_of_the_fee_says_nothing_about_who()
    {
        app.SkipIfUnavailable();
        Assert.Equal("DossierId,HasFee,Minutes,ServiceTypeId,TenantId,TimeEntryId", await app.ScalarAsync<string>(
            "SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'FeeUses'"));
    }
}
