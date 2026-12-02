using BL.Effort;
using DTO;
using Enums;

namespace Maentl.Tests;

public class EffortServiceTests
{
    private static EffortService CreateService() => new(
    [
        new EmailEffortStrategy(),
        new CalendarEffortStrategy(),
        new DocumentEffortStrategy(),
    ]);

    [Theory]
    [InlineData("Quick question", "client@example.com", EmailEffortStrategy.DefaultMinutes)]
    [InlineData("Final REPORT due", "client@example.com", EmailEffortStrategy.HeavyMinutes)]
    [InlineData("Aangifte IB 2025", "client@example.com", EmailEffortStrategy.HeavyMinutes)]
    [InlineData("Hello", "partner@firm.nl", EmailEffortStrategy.HeavyMinutes)]
    public void Email_estimate_follows_subject_and_sender(string subject, string sender, double expected)
    {
        var minutes = CreateService().EstimateMinutes(new EmailActivityDto { Subject = subject, Sender = sender });

        Assert.Equal(expected, minutes);
    }

    [Fact]
    public void Email_with_missing_fields_gets_default_instead_of_crashing()
    {
        var minutes = CreateService().EstimateMinutes(new EmailActivityDto());

        Assert.Equal(EmailEffortStrategy.DefaultMinutes, minutes);
    }

    [Fact]
    public void Meeting_takes_exactly_its_scheduled_length()
    {
        var start = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var meeting = new CalendarEventDto { StartTime = start, EndTime = start.AddMinutes(50), IsPrivate = true };

        Assert.Equal(50, CreateService().EstimateMinutes(meeting));
    }

    [Fact]
    public void Meeting_ending_before_it_starts_counts_as_zero()
    {
        var start = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var meeting = new CalendarEventDto { StartTime = start, EndTime = start.AddMinutes(-30) };

        Assert.Equal(0, CreateService().EstimateMinutes(meeting));
    }

    [Theory]
    [InlineData("Jaarrapport 2025", 60)]
    [InlineData("Overeenkomst opdracht", 45)]
    [InlineData("Factuur december", 20)]
    [InlineData("Notes", DocumentEffortStrategy.DefaultMinutes)]
    public void Document_estimate_follows_title(string title, double expected)
    {
        Assert.Equal(expected, CreateService().EstimateMinutes(new DocumentDto { Title = title }));
    }

    [Fact]
    public void Unknown_activity_type_is_rejected()
    {
        Assert.Throws<NotSupportedException>(() => CreateService().EstimateMinutes("not an activity"));
    }

    [Fact]
    public void Two_strategies_for_the_same_type_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new EffortService([new EmailEffortStrategy(), new EmailEffortStrategy()]));
    }

    [Theory]
    [InlineData(WorkSource.Email, EffortMethod.EmailEstimation)]
    [InlineData(WorkSource.Calendar, EffortMethod.CalendarParser)]
    [InlineData(WorkSource.Document, EffortMethod.FileCheckIn)]
    [InlineData(WorkSource.Verbal, EffortMethod.Manual)]
    public void Method_matches_source(WorkSource source, EffortMethod expected)
    {
        Assert.Equal(expected, CreateService().MethodFor(source));
    }
}
