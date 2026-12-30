using System.Net;
using System.Text;
using System.Text.Json;
using DTO;
using Enums;
using Midiora.Desktop.Core.Sync;

namespace Midiora.Desktop.Tests;

/// <summary>Reversible stand-in for DPAPI that still proves the file on disk is not plain JSON.</summary>
internal sealed class XorProtector : IDataProtector
{
    public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();
    public byte[] Unprotect(byte[] data) => Protect(data);
}

/// <summary>A fake Midiora server: token endpoint plus ingest, with switchable behaviour.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public bool Revoked { get; set; }
    public bool Down { get; set; }
    public bool Paused { get; set; }
    public string[]? ExcludedApps { get; set; }
    public object? ReadDocuments { get; set; }
    public List<string?> Apps { get; } = [];
    public string? RefuseTitleContaining { get; set; }
    public List<int> BatchSizes { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("No route to host.");
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/connect/token")
            return Revoked
                ? Json(HttpStatusCode.BadRequest, new { error = "invalid_grant", error_description = "Revoked." })
                : Json(HttpStatusCode.OK, new { access_token = "token", expires_in = 900 });

        if (path == "/api/ingest/session")
            return Json(HttpStatusCode.OK, new
            {
                deviceId = Guid.NewGuid(), deviceName = "Laptop", kind = "Desktop", userEmail = "alice@a.test", userName = "Alice",
                browserDomains = Array.Empty<string>(), paused = Paused, pausedUntil = (DateTime?)null, excludedApps = ExcludedApps, readDocuments = ReadDocuments,
            });

        if (path == "/api/ingest/activities")
        {
            if (request.Headers.Authorization?.Parameter != "token") return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var body = JsonSerializer.Deserialize<ActivityBatchRequest>(await request.Content!.ReadAsStringAsync(ct), MidioraApiClient.Json)!;
            BatchSizes.Add(body.Activities.Count);
            Apps.AddRange(body.Activities.Select(a => a.App));
            if (RefuseTitleContaining is { } bad && body.Activities.Any(a => a.Title?.Contains(bad) == true))
                return Json(HttpStatusCode.BadRequest, new { title = "Signal must look like kind:value." });
            return Json(HttpStatusCode.OK, new { accepted = body.Activities.Count, duplicates = 0 });
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}

public sealed class SyncTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("midiora-sync-").FullName;
    private readonly DeviceCredential _device = new(new Uri("https://midiora.test/"), Guid.NewGuid(), Guid.NewGuid(), "secret", "alice@a.test", "Laptop");

    private static ActivityRequest Activity(int i, string title = "A.xlsx - Excel", string app = "EXCEL") => new()
    {
        Source = ActivitySource.Desktop,
        // All of them now, and not i minutes ago: the store keeps only what was sent today, also just after midnight.
        StartedAt = DateTime.UtcNow,
        EndedAt = DateTime.UtcNow.AddMinutes(1),
        App = app,
        Title = title,
        ContentHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(i))),
    };

    private (SyncEngine Engine, LocalStore Store, FakeServer Server) Create()
    {
        var server = new FakeServer();
        var store = new LocalStore(_folder, new XorProtector());
        return (new SyncEngine(new MidioraApiClient(new HttpClient(server)), store), store, server);
    }

    [Fact]
    public void Store_survives_a_restart_and_is_not_plain_text_on_disk()
    {
        var store = new LocalStore(_folder, new XorProtector());
        store.SaveCredential(_device);
        store.Enqueue(Activity(1));

        var reopened = new LocalStore(_folder, new XorProtector());
        Assert.Equal(_device, reopened.LoadCredential());
        Assert.Equal(1, reopened.PendingCount);
        Assert.DoesNotContain("alice@a.test", File.ReadAllText(Path.Combine(_folder, "device.bin")));

        reopened.Clear();
        Assert.Null(new LocalStore(_folder, new XorProtector()).LoadCredential());
    }

    [Fact]
    public async Task Sends_in_batches_and_moves_items_to_sent()
    {
        var (engine, store, server) = Create();
        for (var i = 0; i < 250; i++) store.Enqueue(Activity(i));

        var result = await engine.SyncOnceAsync(_device, CancellationToken.None);

        Assert.Equal(SyncOutcome.Sent, result.Outcome);
        Assert.Equal(250, result.Sent);
        Assert.Equal([200, 50], server.BatchSizes);
        Assert.Equal(0, store.PendingCount);
        Assert.Equal(250, store.Snapshot().SentToday.Count);
    }

    [Fact]
    public async Task One_refused_block_does_not_block_the_rest()
    {
        var (engine, store, server) = Create();
        server.RefuseTitleContaining = "BAD";
        store.Enqueue(Activity(1));
        store.Enqueue(Activity(2, "BAD"));
        store.Enqueue(Activity(3));

        var result = await engine.SyncOnceAsync(_device, CancellationToken.None);

        Assert.Equal(2, result.Sent);
        Assert.Equal(1, result.Dropped);
        Assert.Equal(0, store.PendingCount);
    }

    [Fact]
    public async Task Offline_keeps_everything_queued()
    {
        var (engine, store, server) = Create();
        server.Down = true;
        store.Enqueue(Activity(1));

        var result = await engine.SyncOnceAsync(_device, CancellationToken.None);

        Assert.Equal(SyncOutcome.Offline, result.Outcome);
        Assert.Equal(1, store.PendingCount);
    }

    [Fact]
    public async Task A_pause_in_the_web_app_is_reported_every_round_also_with_nothing_to_send()
    {
        var (engine, store, server) = Create();
        server.Paused = true;
        var result = await engine.SyncOnceAsync(_device, CancellationToken.None);
        Assert.Equal(SyncOutcome.NothingToSend, result.Outcome);
        Assert.True(result.Session!.Paused);

        server.Paused = false;
        store.Enqueue(Activity(1)); // what is waiting still goes out; the server drops what falls in the pause
        result = await engine.SyncOnceAsync(_device, CancellationToken.None);
        Assert.Equal(SyncOutcome.Sent, result.Outcome);
        Assert.False(result.Session!.Paused);

        server.Down = true;
        Assert.Null((await engine.SyncOnceAsync(_device, CancellationToken.None)).Session); // unknown: the app keeps what it knew
    }

    [Fact]
    public async Task What_the_firm_never_records_does_not_leave_the_computer()
    {
        var (engine, store, server) = Create();
        store.Enqueue(Activity(1, "Mam - Signal", "Signal")); // recorded before the firm put it on the list
        store.Enqueue(Activity(2));
        server.ExcludedApps = ["signal"];

        await engine.SyncOnceAsync(_device, CancellationToken.None);
        Assert.Equal(["EXCEL"], server.Apps);
        Assert.Equal(0, store.PendingCount);
        Assert.Single(store.Snapshot().SentToday); // removed, not shown as sent

        // Known after a restart without network, and on disk only encrypted.
        Assert.Equal(["signal"], new LocalStore(_folder, new XorProtector()).ExcludedApps);
        Assert.DoesNotContain("signal", File.ReadAllText(Path.Combine(_folder, "firm.bin")));

        server.ExcludedApps = null; // an older server says nothing: keep what was known
        await engine.SyncOnceAsync(_device, CancellationToken.None);
        Assert.Equal(["signal"], store.ExcludedApps);

        server.ExcludedApps = [];
        await engine.SyncOnceAsync(_device, CancellationToken.None);
        Assert.Empty(new LocalStore(_folder, new XorProtector()).ExcludedApps);

        store.Exclude(["signal"]);
        store.Clear(); // paired with another firm after this
        Assert.Empty(store.ExcludedApps);
        Assert.Empty(new LocalStore(_folder, new XorProtector()).ExcludedApps);
    }

    [Fact]
    public async Task Documents_are_read_only_once_the_server_said_so()
    {
        var (engine, store, server) = Create();
        LocalStore Restarted() => new(_folder, new XorProtector());
        async Task HearAsync(object? answer) { server.ReadDocuments = answer; await engine.SyncOnceAsync(_device, CancellationToken.None); }

        Assert.False(store.ReadsDocuments); // just paired: not known yet
        await HearAsync(true);
        Assert.True(store.ReadsDocuments && Restarted().ReadsDocuments);

        await HearAsync(false);
        Assert.False(store.ReadsDocuments || Restarted().ReadsDocuments); // also after a restart without network
        server.Down = true;
        await engine.SyncOnceAsync(_device, CancellationToken.None);
        server.Down = false;
        await HearAsync(null); // nothing said, or something strange: as it was
        await HearAsync("yes");
        await HearAsync(1);
        Assert.False(store.ReadsDocuments || Restarted().ReadsDocuments);

        // A damaged file is no permission.
        await HearAsync(true);
        File.WriteAllBytes(Path.Combine(_folder, "documents.bin"), [1, 2, 3]);
        Assert.False(Restarted().ReadsDocuments);

        // Another firm starts from nothing.
        store.Clear();
        Assert.False(store.ReadsDocuments);
        store.SetReadsDocuments(true); // a round of sending that was still under way
        Assert.False(store.ReadsDocuments || File.Exists(Path.Combine(_folder, "documents.bin")));
        store.SaveCredential(_device);
        Assert.False(store.ReadsDocuments);
    }

    [Fact]
    public async Task Revoked_device_is_reported()
    {
        var (engine, store, server) = Create();
        server.Revoked = true;
        store.Enqueue(Activity(1));

        Assert.Equal(SyncOutcome.Revoked, (await engine.SyncOnceAsync(_device, CancellationToken.None)).Outcome);
    }

    [Fact]
    public void User_can_remove_a_block_before_it_is_sent()
    {
        var store = new LocalStore(_folder, new XorProtector());
        var activity = Activity(1);
        store.Enqueue(activity);
        Assert.True(store.RemovePending(activity.ContentHash!));
        Assert.Equal(0, store.PendingCount);
    }

    [Theory]
    [InlineData("https://midiora.firm.nl", true)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("http://midiora.firm.nl", false)]   // plain HTTP only to this machine
    [InlineData("https://user:pw@midiora.firm.nl", false)]
    [InlineData("not a url", false)]
    public void Server_address_must_be_https(string address, bool valid)
    {
        if (valid) Assert.NotNull(MidioraApiClient.ValidateServer(address));
        else Assert.Throws<ArgumentException>(() => MidioraApiClient.ValidateServer(address));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
