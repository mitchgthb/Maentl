using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests;

/// <summary>The timeline builder, the rules engine and the planner, without a database.</summary>
public sealed class SuggestionEngineTests
{
    private static readonly DateTime T0 = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

    private static readonly ClientFacts Jansen = new(Guid.NewGuid(), "1042", "Jansen B.V.", "12345678", "NL123456789B01",
        ["jansen.nl"], ["1042 Jansen"], ["piet@jansen.nl"]);
    private static readonly ClientFacts Bakker = new(Guid.NewGuid(), "2077", "Bakkerij De Molen", null, null,
        ["demolen.nl"], [], []);

    private static ActivityEvent Act(ActivitySource source, double fromMin, double toMin, string? title = null, string? reference = null,
        string? app = null, params string[] signals) => new()
    {
        Id = Guid.NewGuid(),
        Source = source,
        StartedAt = T0.AddMinutes(fromMin),
        EndedAt = T0.AddMinutes(toMin),
        Title = title,
        Reference = reference,
        App = app ?? source.ToString(),
        Signals = [.. signals],
    };

    private static AttributionRules Rules(params DossierFacts[] dossiers) => new([Jansen, Bakker], dossiers);

    [Fact]
    public void Timeline_browser_detail_wins_over_the_desktop_and_calls_win_over_both()
    {
        var chrome = Act(ActivitySource.Desktop, 0, 60, "Google Chrome", app: "chrome");
        var page = Act(ActivitySource.Browser, 10, 30, "Mijn Belastingdienst");
        var call = Act(ActivitySource.Call, 20, 25, "Call");

        var segments = Timeline.Build([chrome, page, call], T0, T0.AddHours(1));

        Assert.Equal(
            [(0, 10, chrome), (10, 20, page), (20, 25, call), (25, 30, page), (30, 60, chrome)],
            segments.Select(s => ((int)(s.Start - T0).TotalMinutes, (int)(s.End - T0).TotalMinutes, s.Activity)).ToList());
        Assert.Equal(60, segments.Sum(s => s.Minutes)); // overlaps are never counted twice
    }

    [Fact]
    public void Timeline_clips_to_the_day_skips_mail_and_open_activity_and_takes_out_decided_time()
    {
        var overnight = Act(ActivitySource.Desktop, -30, 30, "Excel");
        var mail = Act(ActivitySource.Mail, 0, 10, "Re: aangifte");
        var open = new ActivityEvent { Id = Guid.NewGuid(), Source = ActivitySource.Desktop, StartedAt = T0, EndedAt = null };

        var segments = Timeline.Build([overnight, mail, open], T0, T0.AddHours(1));
        Assert.Equal((T0, T0.AddMinutes(30)), (segments.Single().Start, segments.Single().End));

        var left = Timeline.Without(segments, s => [(T0.AddMinutes(10), T0.AddMinutes(20))]);
        Assert.Equal([10.0, 10.0], left.Select(s => s.Minutes).ToList());
    }

    [Fact]
    public void Rules_each_signal_kind_finds_the_client_with_its_reason()
    {
        var rules = Rules();
        Assert.Equal((Jansen.Id, 0.95), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "client:1042"))));
        Assert.Equal((Jansen.Id, 0.9), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "kvk:12345678"))));
        Assert.Equal((Jansen.Id, 0.85), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "email:piet@jansen.nl"))));
        Assert.Equal((Jansen.Id, 0.75), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "domain:jansen.nl"))));
        Assert.Equal((Jansen.Id, 0.7), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "name:jansen bv"))));
        Assert.Equal((Jansen.Id, 0.85), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", @"K:\Klanten\1042 Jansen\IB 2025\x.xlsx"))));
        Assert.Equal((Jansen.Id, 0.75), Pick(rules.Attribute(Act(ActivitySource.Browser, 0, 5, "x", "https://portal.jansen.nl/facturen"))));
        Assert.Equal((Bakker.Id, 0.6), Pick(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "Offerte Bakkerij de Molen.docx"))));

        var reason = rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: "kvk:12345678")).Reasons.Single();
        Assert.Equal("KvK number 12345678", reason);
    }

    [Fact]
    public void Rules_agreeing_evidence_adds_up_and_two_clients_make_it_unsure()
    {
        var rules = Rules();
        var both = rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: ["client:1042", "domain:jansen.nl"]));
        Assert.Equal(Jansen.Id, both.ClientId);
        Assert.Equal(0.99, both.Confidence); // 1 - 0.05 × 0.25, capped

        var mixed = rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "x", signals: ["domain:jansen.nl", "domain:demolen.nl"]));
        Assert.Equal(0.38, mixed.Confidence); // 0.75, halved
        Assert.Contains("another client matches as well", mixed.Reasons);

        Assert.Null(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "Inbox - Outlook", signals: "domain:unknown.nl")).ClientId);
        // Short numbers in titles are not trusted ("2025" is a year, "12" a page).
        Assert.Null(rules.Attribute(Act(ActivitySource.Desktop, 0, 5, "Page 12 of 1042x")).ClientId);
    }

    [Fact]
    public void Rules_pick_the_dossier_by_year_and_service_else_the_nearest_deadline()
    {
        var ib2025 = new DossierFacts(Guid.NewGuid(), Jansen.Id, Guid.NewGuid(), "IB-aangifte", 2025, new DateOnly(2026, 5, 1));
        var vpb2025 = new DossierFacts(Guid.NewGuid(), Jansen.Id, Guid.NewGuid(), "VPB-aangifte", 2025, new DateOnly(2026, 3, 1));
        var rules = Rules(ib2025, vpb2025);

        var (byName, certain, _) = rules.PickDossier(Jansen.Id, [Act(ActivitySource.Desktop, 0, 5, "IB 2025 Jansen.xlsx")]);
        Assert.Equal((ib2025, 1.0), (byName, certain));

        var (fallback, unsure, why) = rules.PickDossier(Jansen.Id, [Act(ActivitySource.Desktop, 0, 5, "Jansen notes")]);
        Assert.Equal(vpb2025, fallback);
        Assert.True(unsure < 1);
        Assert.Contains("nearest deadline", why);

        Assert.Null(rules.PickDossier(Bakker.Id, []).Dossier);
    }

    [Fact]
    public void Planner_groups_work_per_client_keeps_short_glances_and_counts_only_real_time()
    {
        var timeline = Timeline.Build(
        [
            Act(ActivitySource.Desktop, 0, 20, "IB 2025 Jansen.xlsx", signals: "client:1042"),
            Act(ActivitySource.Desktop, 20, 21, "Inbox - Outlook", app: "OUTLOOK"),           // a glance: stays with Jansen
            Act(ActivitySource.Desktop, 21, 40, "Aangifte Jansen", signals: "kvk:12345678"),
            Act(ActivitySource.Desktop, 43, 50, "Jansen memo", signals: "client:1042"),        // 3-minute break: same suggestion
            Act(ActivitySource.Desktop, 60, 90, "Offerte", signals: "domain:demolen.nl"),
            Act(ActivitySource.Desktop, 90, 100, "Nieuws", app: "chrome"),                   // no client
        ], T0, T0.AddHours(3));

        var planned = SuggestionPlanner.Plan(timeline, Rules());

        Assert.Equal(3, planned.Count);
        var jansen = planned[0];
        Assert.Equal((Jansen.Id, 47, T0, T0.AddMinutes(50)), (jansen.ClientId, jansen.Minutes, jansen.Start, jansen.End)); // 50 minus the break
        Assert.Equal(4, jansen.ActivityEventIds.Count);
        Assert.StartsWith("Client number 1042", jansen.Reason);
        Assert.Contains("no open dossier", jansen.Reason);

        Assert.Equal((Bakker.Id, 30), (planned[1].ClientId, planned[1].Minutes));
        Assert.Equal((null, 10, 0.0), (planned[2].ClientId, planned[2].Minutes, planned[2].Confidence));
        Assert.Equal("No client found. other browsing 10m", planned[2].Reason);
    }

    [Fact]
    public void Planner_does_not_glue_a_glance_to_a_client_when_the_client_changes()
    {
        var timeline = Timeline.Build(
        [
            Act(ActivitySource.Desktop, 0, 10, "a", signals: "client:1042"),
            Act(ActivitySource.Desktop, 10, 11, "Inbox", app: "OUTLOOK"),
            Act(ActivitySource.Desktop, 11, 20, "b", signals: "client:2077"),
        ], T0, T0.AddHours(1));

        var planned = SuggestionPlanner.Plan(timeline, Rules());
        Assert.Equal([Jansen.Id, null, Bakker.Id], planned.Select(p => p.ClientId).ToList());
    }

    [Fact]
    public void Firm_days_run_from_Dutch_midnight_to_midnight()
    {
        var (from, to) = FirmClock.Day(new DateOnly(2026, 12, 2));
        Assert.Equal(new DateTime(2026, 12, 1, 23, 0, 0, DateTimeKind.Utc), from); // CET = UTC+1
        Assert.Equal(TimeSpan.FromHours(24), to - from);
        Assert.Equal(TimeSpan.FromHours(23), FirmClock.Day(new DateOnly(2026, 3, 29)).To - FirmClock.Day(new DateOnly(2026, 3, 29)).From); // DST starts
        Assert.Equal(new DateOnly(2026, 12, 2), FirmClock.LocalDate(new DateTime(2026, 12, 1, 23, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Context_business_site_between_work_for_one_client_goes_to_that_client_as_a_guess()
    {
        var timeline = Timeline.Build(
        [
            Act(ActivitySource.Desktop, 0, 20, "IB 2025 Jansen.xlsx", signals: "client:1042"),
            Act(ActivitySource.Browser, 21, 31, "Mijn Belastingdienst", "https://mijn.belastingdienst.nl/aanslagen"),
            Act(ActivitySource.Desktop, 32, 40, "Aangifte Jansen", signals: "kvk:12345678"),
        ], T0, T0.AddHours(1));

        var planned = SuggestionPlanner.Plan(timeline, Rules()).Single();
        Assert.Equal((Jansen.Id, 38), (planned.ClientId, planned.Minutes));
        Assert.Contains("Business site between work for Jansen B.V.", planned.Reason);
        Assert.Equal(SuggestionPlanner.ContextCap, planned.Confidence); // never "sure" with a guess in it: the user checks it
    }

    [Theory]
    [InlineData(ActivitySource.Browser, "https://mijn.belastingdienst.nl", 2077, 10)] // different clients either side
    [InlineData(ActivitySource.Desktop, @"C:\notes.txt", 1042, 10)]                // desktop windows never
    [InlineData(ActivitySource.Browser, null, 1042, 10)]                           // "Other browsing": no address
    [InlineData(ActivitySource.Browser, "https://mijn.belastingdienst.nl", 1042, 16)] // longer than 15 minutes
    public void Context_rule_stays_out_otherwise(ActivitySource source, string? reference, int nextClient, int minutes)
    {
        var timeline = Timeline.Build(
        [
            Act(ActivitySource.Desktop, 0, 20, "a", signals: "client:1042"),
            Act(source, 20, 20 + minutes, "Portal", reference),
            Act(ActivitySource.Desktop, 20 + minutes, 40 + minutes, "b", signals: $"client:{nextClient}"),
        ], T0, T0.AddHours(2));

        var planned = SuggestionPlanner.Plan(timeline, Rules());
        Assert.Null(planned[1].ClientId);
    }

    [Fact]
    public void Learning_keys_ignore_the_app_suffix_query_and_case_and_skip_other_browsing()
    {
        string[] Keys(string? title, string? reference = null, string app = "EXCEL") =>
            [.. LearningKeys.For(new ActivityEvent { Source = ActivitySource.Desktop, App = app, Title = title, Reference = reference })];

        Assert.Equal(Keys("IB 2025.xlsx - Excel"), Keys("ib 2025.xlsx  —  Excel"));
        Assert.NotEqual(Keys("IB 2025.xlsx - Excel"), Keys("IB 2025.xlsx - Excel", app: "WINWORD")); // same title, other app
        Assert.Equal(Keys(null, "https://Mijn.belastingdienst.nl/aanslagen/?id=1"), Keys(null, "https://mijn.belastingdienst.nl/aanslagen#top"));
        Assert.Empty(Keys(LearningKeys.OtherBrowsing));
        Assert.Empty(Keys("ab - Excel")); // too short to mean anything
        Assert.All(Keys("IB 2025.xlsx", @"K:\x.xlsx"), k => Assert.Matches("^[0-9a-f]{64}$", k)); // only hashes
    }

    [Fact]
    public void Learned_matches_grow_surer_with_bookings_and_cancel_out_when_shared()
    {
        var page = Act(ActivitySource.Browser, 0, 10, "Aanslagen - Mijn Belastingdienst", "https://mijn.belastingdienst.nl/aanslagen");
        var (title, address) = (LearningKeys.For(page)[0], LearningKeys.For(page)[1]);
        AttributionRules With(params (string Key, Guid Client, int Count)[] memory) => new([Jansen, Bakker], [],
            new LearnedMatches(memory.GroupBy(m => m.Key).ToDictionary(g => g.Key, g => (IReadOnlyList<(Guid, int)>)[.. g.Select(m => (m.Client, m.Count))])));

        var once = With((title, Jansen.Id, 1), (address, Jansen.Id, 1)).Attribute(page);
        Assert.Equal((Jansen.Id, 0.65), Pick(once)); // title and address say the same thing: counted once
        Assert.Equal("You booked this to Jansen B.V. before (1x)", once.Reasons.Single());

        Assert.Equal(0.75, With((title, Jansen.Id, 2)).Attribute(page).Confidence);
        Assert.Equal(0.8, With((title, Jansen.Id, 5)).Attribute(page).Confidence);
        Assert.Equal(0.8, With((title, Jansen.Id, 3), (title, Bakker.Id, 1)).Attribute(page).Confidence); // 75%: still Jansen's
        Assert.Null(With((title, Jansen.Id, 2), (title, Bakker.Id, 2)).Attribute(page).ClientId);          // booked to both: says nothing
        Assert.Null(With((title, Guid.NewGuid(), 4)).Attribute(page).ClientId);                               // a client no longer active
    }

    [Fact]
    public void Business_sites_without_a_client_get_their_own_suggestion_named_by_site()
    {
        var timeline = Timeline.Build(
        [
            Act(ActivitySource.Browser, 0, 3, "Other browsing", app: "Firefox"),
            Act(ActivitySource.Browser, 3, 4, "Voorlopige aanslag | Belastingdienst", "https://www.belastingdienst.nl/a", app: "Firefox"),
            Act(ActivitySource.Desktop, 4, 4.1, "Hulp | Belastingdienst — Mozilla Firefox", app: "firefox"), // extension a moment behind
            Act(ActivitySource.Browser, 4.1, 5, "Toeslagen | Dienst Toeslagen", "https://www.toeslagen.nl", app: "Firefox"),
            Act(ActivitySource.Desktop, 5, 7, "Vite — Mozilla Firefox", app: "firefox"),
        ], T0, T0.AddHours(1));

        var planned = SuggestionPlanner.Plan(timeline, Rules());

        Assert.Equal(["No client found. other browsing 3m", "No client found. Belastingdienst 1m, Dienst Toeslagen 1m", "No client found. other browsing 2m"],
            planned.Select(p => p.Reason).ToArray());
        Assert.Equal(3, planned[1].ActivityEventIds.Count); // the visit stays whole
    }

    private static (Guid?, double) Pick(Attribution a) => (a.ClientId, a.Confidence);

    [Fact]
    public void A_meeting_stays_apart_from_other_work_for_the_same_client()
    {
        var before = Act(ActivitySource.Desktop, 0, 30, signals: "client:1042");
        var meeting = Act(ActivitySource.Calendar, 30, 60, "Overleg", app: BL.Microsoft365.Meetings.Meeting, signals: "email:piet@jansen.nl");
        var next = Act(ActivitySource.Calendar, 60, 90, "Vervolg", app: BL.Microsoft365.Meetings.Meeting, signals: "email:piet@jansen.nl");
        var after = Act(ActivitySource.Desktop, 90, 120, signals: "client:1042");

        var planned = SuggestionPlanner.Plan(Timeline.Build([before, meeting, next, after], T0, T0.AddHours(3)), Rules());
        Assert.Equal([30, 30, 30, 30], planned.Select(p => p.Minutes));
        Assert.All(planned, p => Assert.Equal(Jansen.Id, p.ClientId));
        Assert.Equal([false, true, true, false], planned.Select(p => p.Reason.Contains(SuggestionPlanner.PlannedReason)));
        Assert.Equal([0.95, 0.7, 0.7, 0.95], planned.Select(p => p.Confidence));
        Assert.Contains("Meeting with piet@jansen.nl", planned[1].Reason);
    }

    [Fact]
    public void An_appointment_with_yourself_fills_real_gaps_only()
    {
        var own = Act(ActivitySource.Calendar, 0, 60, "1042", app: BL.Microsoft365.Meetings.Own);
        var work = new[] { Act(ActivitySource.Desktop, 0, 20), Act(ActivitySource.Desktop, 23, 40) };
        var planned = SuggestionPlanner.Plan(Timeline.Build([own, .. work], T0, T0.AddHours(1)), Rules());
        Assert.Equal([(null, 37), ((Guid?)Jansen.Id, 20)], planned.Select(p => (p.ClientId, p.Minutes)));
    }

    [Fact]
    public void Only_addresses_of_clients_become_signals()
    {
        Assert.Equal(["domain:demolen.nl", "domain:jansen.nl", "email:piet@jansen.nl"],
            Rules().SignalsOf(["Piet@Jansen.nl", "x@mail.demolen.nl", "mama@example.com", "x@notjansen.nl", "/o=exchange/cn=x", ""]));
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = T0;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void The_calendar_is_not_asked_again_within_half_a_minute()
    {
        var clock = new TestClock();
        var reads = new BL.Microsoft365.MicrosoftReads(clock);
        var account = new BL.Microsoft365.MicrosoftAccount365(Guid.NewGuid(), T0, false);
        var day = new DateOnly(2026, 12, 2);
        Assert.Null(reads.Recent(account, day));
        var read = new BL.Microsoft365.MicrosoftDay(MicrosoftRead.Read, MicrosoftRead.Unavailable);
        reads.Remember(account, day, read);
        Assert.Equal(read, reads.Recent(account, day));
        Assert.Null(reads.Recent(account, day.AddDays(1)));
        Assert.Null(reads.Recent(account with { ConnectedAt = T0.AddDays(1) }, day)); // connected again
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.Null(reads.Recent(account, day));
    }
}
