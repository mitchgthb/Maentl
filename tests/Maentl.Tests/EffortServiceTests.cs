using BL.Effort;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests;

public class EffortServiceTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private static EffortService CreateService() =>
        new([new MeasuredEffortStrategy(), new CalendarEffortStrategy(), new MailEffortStrategy()]);

    private static ActivityEvent Activity(ActivitySource source, int? minutes = null, string? title = null) => new()
    {
        Source = source,
        StartedAt = Start,
        EndedAt = minutes is null ? null : Start.AddMinutes(minutes.Value),
        Title = title,
    };

    [Theory]
    [InlineData("Quick question", MailEffortStrategy.DefaultMinutes)]
    [InlineData("Final REPORT due", MailEffortStrategy.HeavyMinutes)]
    [InlineData("Aangifte IB 2025", MailEffortStrategy.HeavyMinutes)]
    [InlineData("Concept jaarrekening", MailEffortStrategy.HeavyMinutes)]
    [InlineData(null, MailEffortStrategy.DefaultMinutes)]
    public void Mail_estimate_follows_subject(string? subject, double expected)
    {
        Assert.Equal(expected, CreateService().EstimateMinutes(Activity(ActivitySource.Mail, title: subject)));
    }

    [Theory]
    [InlineData(ActivitySource.Calendar)]
    [InlineData(ActivitySource.Desktop)]
    [InlineData(ActivitySource.Browser)]
    [InlineData(ActivitySource.Call)]
    [InlineData(ActivitySource.Manual)]
    public void Measured_sources_take_exactly_their_length(ActivitySource source)
    {
        Assert.Equal(50, CreateService().EstimateMinutes(Activity(source, minutes: 50)));
    }

    [Fact]
    public void Activity_ending_before_it_starts_counts_as_zero()
    {
        Assert.Equal(0, CreateService().EstimateMinutes(Activity(ActivitySource.Desktop, minutes: -30)));
    }

    [Fact]
    public void Activity_without_end_counts_as_zero()
    {
        Assert.Equal(0, CreateService().EstimateMinutes(Activity(ActivitySource.Browser)));
    }

    [Fact]
    public void Source_without_strategy_is_rejected()
    {
        var service = new EffortService([new MailEffortStrategy()]);
        Assert.Throws<NotSupportedException>(() => service.EstimateMinutes(Activity(ActivitySource.Desktop, 10)));
    }

    [Fact]
    public void Two_strategies_for_the_same_source_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new EffortService([new MailEffortStrategy(), new MailEffortStrategy()]));
    }
}
