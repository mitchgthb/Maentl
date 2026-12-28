using BL.Microsoft365;
using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests;

/// <summary>Which measured minutes a sent message gets, without a database.</summary>
public sealed class MailTimeTests
{
    private static readonly DateTime T0 = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);
    private const string WebMail = "https://outlook.cloud.microsoft/mail/inbox/id/AAQk";

    private static readonly ClientFacts Jansen = new(Guid.NewGuid(), "1042", "Jansen Installatietechniek BV", null, null, ["jansen.nl"], [], ["piet@jansen.nl"]);
    private static readonly ClientFacts DeVries = new(Guid.NewGuid(), "2077", "Bakkerij De Vries VOF", null, null, [], [], []);
    private static readonly AttributionRules Rules = new([Jansen, DeVries], []);

    private static ActivityEvent Act(ActivitySource source, DateTime from, DateTime to, string? app = null, string? title = null, string? reference = null, params string[] signals) =>
        new() { Id = Guid.NewGuid(), Source = source, StartedAt = from, EndedAt = to, App = app, Title = title, Reference = reference, Signals = [.. signals] };

    private static ActivityEvent Desk(double from, double to, string app, string? title = null, params string[] signals) =>
        Act(ActivitySource.Desktop, T0.AddMinutes(from), T0.AddMinutes(to), app, title, null, signals);

    private static ActivityEvent Mail(double from, double sent, string subject = "Re: 1042") =>
        Act(ActivitySource.Mail, T0.AddMinutes(from), T0.AddMinutes(sent), Mails.App, subject);

    private static List<PlannedSuggestion> Plan(params ActivityEvent[] all) =>
        SuggestionPlanner.Plan(MailTime.Assign(Timeline.Build(all, T0.AddHours(-1), T0.AddHours(12)), all, Rules), Rules);

    /// <summary>As measured on 28 December 2026, with the times Microsoft gave for the messages.</summary>
    [Fact]
    public void A_real_evening_of_mail_is_divided_over_the_messages()
    {
        static DateTime At(string time) => DateTime.SpecifyKind(DateTime.Parse("2026-12-28T0" + time), DateTimeKind.Utc);
        ActivityEvent Owa(string a, string b) => Act(ActivitySource.Browser, At(a), At(b), "Firefox", "Mail - Test Employee - Outlook", WebMail);
        ActivityEvent App(string app, string a, string b) => Act(ActivitySource.Desktop, At(a), At(b), app);
        SentMail Sent(string id, string subject, string created, string sent) => new(id, subject, At(created), At(sent), true, []);

        SentMail[] sent =
        [
            Sent("1", "Vraag over jaarrekening 2025 - Jansen Installatietechniek BV", "2:39:05", "2:41:30"),
            Sent("2", "Btw-aangifte Q4 - Bakkerij De Vries VOF", "2:42:40", "2:44:08"),
            Sent("3", "Korte vraag", "2:44:50", "2:45:04"),
            Sent("4", "Re: Vraag over jaarrekening 2025 - Jansen Installatietechniek BV", "2:45:53", "2:47:05"),
        ];
        var moments = sent.Select(m => m.Sent).ToList();
        ActivityEvent[] all =
        [
            Owa("2:38:28", "2:38:50"), App("firefox", "2:38:19", "2:38:51"), App("claude", "2:38:51", "2:38:57"), Owa("2:38:57", "2:39:41"),
            App("firefox", "2:38:58", "2:41:39"), Owa("2:39:46", "2:41:38"), App("claude", "2:41:39", "2:42:08"), Owa("2:42:08", "2:42:24"),
            App("firefox", "2:42:09", "2:42:25"), App("claude", "2:42:25", "2:42:34"), Owa("2:42:33", "2:44:11"), App("firefox", "2:42:34", "2:44:12"),
            App("claude", "2:44:12", "2:44:19"), Owa("2:44:18", "2:45:05"), App("firefox", "2:44:19", "2:45:06"), App("claude", "2:45:06", "2:45:31"),
            App("firefox", "2:45:31", "2:47:09"), Owa("2:45:47", "2:45:50"), Owa("2:45:50", "2:47:08"),
            .. sent.Select(m => Act(ActivitySource.Mail, Mails.Start(m, moments, At("0:00:00")), m.Sent, Mails.App, m.Subject)),
        ];

        var timeline = Timeline.Build(all, At("0:00:00"), At("9:00:00"));
        var divided = MailTime.Assign(timeline, all, Rules);
        Assert.Equal(timeline.Sum(s => s.Minutes), divided.Sum(s => s.Minutes), 6); // divided, not added
        var planned = SuggestionPlanner.Plan(divided, Rules).Where(p => p.ClientId is not null).ToList();
        Assert.Equal([(Jansen.Id, 3), (DeVries.Id, 2), (Jansen.Id, 1)], planned.Select(p => (p.ClientId!.Value, p.Minutes)));
        Assert.Equal([At("2:41:30"), At("2:44:08"), At("2:47:05")], planned.Select(p => p.End));
    }

    [Fact]
    public void Time_counts_from_shortly_before_the_draft_and_never_twice()
    {
        SentMail M(double created, double sent) => new("x", null, T0.AddMinutes(created), T0.AddMinutes(sent), true, []);
        Assert.Equal(T0.AddMinutes(25), Mails.Start(M(30, 40), [T0.AddMinutes(10), T0.AddMinutes(40), T0.AddMinutes(50)], T0));
        Assert.Equal(T0.AddMinutes(33), Mails.Start(M(30, 40), [T0.AddMinutes(33)], T0)); // another one went out in between
        Assert.Equal(T0.AddMinutes(35), Mails.Start(M(45, 40), [], T0)); // no draft seen
        Assert.Equal(T0, Mails.Start(M(-600, 40), [], T0)); // an old draft counts from the start of the day
    }

    [Fact]
    public void One_message_is_one_suggestion_and_the_rest_of_Outlook_stays_apart()
    {
        var outlook = Desk(0, 40, "OUTLOOK");
        var planned = Plan(outlook, Mail(20, 30));
        Assert.Equal([(null, 20), ((Guid?)Jansen.Id, 10), (null, 10)], planned.Select(p => (p.ClientId, p.Minutes)));
        Assert.Contains("Client number 1042 in the subject", planned[1].Reason);
        Assert.Contains(outlook.Id, planned[1].ActivityEventIds);

        // Work for the same client around it is not swallowed, nor two messages joined.
        planned = Plan(Desk(0, 10, "EXCEL", null, "client:1042"), Desk(10, 30, "olk.exe"), Mail(10, 20), Mail(20, 30));
        Assert.Equal([10, 10, 10], planned.Select(p => p.Minutes));
    }

    [Fact]
    public void A_glance_away_belongs_to_the_message_and_other_work_does_not()
    {
        // A minute in another program, then three minutes in a file of another client.
        var planned = Plan(Desk(0, 5, "outlook"), Desk(5, 6, "Teams"), Desk(6, 10, "outlook"), Desk(10, 13, "EXCEL", null, "client:2077"), Desk(13, 20, "outlook"), Mail(0, 20));
        Assert.Equal([((Guid?)Jansen.Id, 17), (DeVries.Id, 3)], planned.Select(p => (p.ClientId, p.Minutes)));

        // Reading another client's message is not time for this one, and after a long break counting stops.
        planned = Plan(Desk(0, 5, "outlook"), Desk(5, 9, "outlook", "Bakkerij De Vries - Message"), Desk(9, 12, "outlook"), Mail(8, 12));
        Assert.Contains(planned, p => p.ClientId == Jansen.Id && p.Minutes == 3);
        planned = Plan(Desk(0, 10, "outlook"), Desk(10, 17, "EXCEL"), Desk(17, 20, "outlook"), Mail(0, 20));
        Assert.Contains(planned, p => p.ClientId == Jansen.Id && p.Minutes == 3);
    }

    [Fact]
    public void Time_away_right_after_the_message_before_does_not_count()
    {
        // Ten seconds of Outlook left over, then a minute elsewhere, then two minutes of writing.
        var planned = Plan(Desk(0, 0.17, "outlook"), Desk(0.17, 1.17, "Teams"), Desk(1.17, 3.17, "outlook"), Mail(0, 3.17));
        Assert.Equal((2, T0.AddMinutes(1.17)), (planned.Single(p => p.ClientId == Jansen.Id).Minutes, planned.Single(p => p.ClientId == Jansen.Id).Start));
    }

    [Fact]
    public void Without_measured_mail_time_nothing_is_made_up()
    {
        Assert.Empty(Plan(Mail(0, 10)));
        Assert.DoesNotContain(Plan(Desk(0, 10, "EXCEL"), Mail(0, 10)), p => p.ClientId is not null);
        Assert.DoesNotContain(Plan(Desk(0, 10, "outlook"), Mail(5, 15)), p => p.ClientId is not null); // sent from a phone later on
        Assert.DoesNotContain(Plan(Desk(0, 10, "outlook"), Mail(0, 10, "Tandarts")), p => p.ClientId is not null);
    }

    [Theory]
    [InlineData(ActivitySource.Desktop, "OUTLOOK", null, true)]
    [InlineData(ActivitySource.Desktop, "olk.exe", null, true)]
    [InlineData(ActivitySource.Desktop, "firefox", null, false)]
    [InlineData(ActivitySource.Browser, "Firefox", WebMail, true)]
    [InlineData(ActivitySource.Browser, "Edge", "https://outlook.office.com/mail", true)]
    [InlineData(ActivitySource.Browser, "Edge", "https://outlook.office.com/calendar/view/week", false)]
    [InlineData(ActivitySource.Browser, "Edge", "https://outlook.office.com.evil.example/mail/", false)]
    [InlineData(ActivitySource.Browser, "Edge", null, false)]
    [InlineData(ActivitySource.Calendar, "outlook", WebMail, false)]
    public void Mail_time_is_Outlook_in_front(ActivitySource source, string app, string? reference, bool expected) =>
        Assert.Equal(expected, Mails.IsMailTime(Act(source, T0, T0.AddMinutes(1), app, "x", reference)));

    [Fact]
    public void The_inbox_learns_nothing_from_the_window_of_web_mail()
    {
        Assert.Empty(LearningKeys.For(Act(ActivitySource.Browser, T0, T0.AddMinutes(9), "Firefox", "Mail - Test Employee - Outlook", WebMail)));
        Assert.NotEmpty(LearningKeys.For(Mail(0, 9)));
    }
}
