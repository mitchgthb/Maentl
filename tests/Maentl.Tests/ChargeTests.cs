using BL.Work;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests;

/// <summary>The amounts themselves; the examples are those of the mail capture design.</summary>
public class ChargeTests
{
    private static ServicePrice Price(int minutes, double? rate, double? fee, string from = "2000-01-01") =>
        new() { StandardMinutes = minutes, HourlyRate = (decimal?)rate, FixedFee = (decimal?)fee, ValidFrom = DateOnly.Parse(from) };

    [Theory]
    // "Client e-mail": €5 standard, €125 an hour
    [InlineData(ChargeBasis.AtLeastStandard, 2, 2, 125.0, 5.0, 5.00)]
    [InlineData(ChargeBasis.AtLeastStandard, 7, 2, 125.0, 5.0, 14.58)]
    // A 45-minute meeting: €75 covers 30 minutes, €125 an hour
    [InlineData(ChargeBasis.Hourly, 45, 30, 125.0, 75.0, 93.75)]
    [InlineData(ChargeBasis.Standard, 45, 30, 125.0, 75.0, 75.00)]
    [InlineData(ChargeBasis.AtLeastStandard, 45, 30, 125.0, 75.0, 93.75)]
    [InlineData(ChargeBasis.StandardPlusExtra, 45, 30, 125.0, 75.0, 106.25)]
    [InlineData(ChargeBasis.Included, 45, 30, 125.0, 75.0, 0.00)]
    // Exactly the standard minutes, and less: only the fee
    [InlineData(ChargeBasis.StandardPlusExtra, 30, 30, 125.0, 75.0, 75.00)]
    [InlineData(ChargeBasis.StandardPlusExtra, 31, 30, 125.0, 75.0, 77.08)]
    [InlineData(ChargeBasis.StandardPlusExtra, 10, 30, 125.0, 75.0, 75.00)]
    // No fixed fee: the standard fee is the standard minutes at the hourly rate
    [InlineData(ChargeBasis.Standard, 10, 30, 125.0, null, 62.50)]
    [InlineData(ChargeBasis.AtLeastStandard, 10, 30, 125.0, null, 62.50)]
    [InlineData(ChargeBasis.StandardPlusExtra, 60, 30, 125.0, null, 125.00)]
    // Half a cent goes up: 3 minutes at €62.50 is €3.125
    [InlineData(ChargeBasis.Hourly, 3, 30, 62.5, null, 3.13)]
    // Nothing to charge with: no amount, never a wrong one
    [InlineData(ChargeBasis.Hourly, 45, 30, null, 75.0, null)]
    [InlineData(ChargeBasis.Standard, 45, 30, null, null, null)]
    [InlineData(ChargeBasis.AtLeastStandard, 45, 30, null, 75.0, null)]
    [InlineData(ChargeBasis.StandardPlusExtra, 10, 30, null, 75.0, null)]
    [InlineData(ChargeBasis.Included, 45, 30, null, null, 0.00)]
    public void Each_basis_has_its_amount(ChargeBasis basis, int actual, int standard, double? rate, double? fee, double? expected) =>
        Assert.Equal((decimal?)expected, Charge.Amount(basis, actual, Price(standard, rate, fee)));

    [Fact]
    public void Every_basis_can_be_charged()
    {
        foreach (var basis in Enum.GetValues<ChargeBasis>()) Assert.NotNull(Charge.Amount(basis, 45, Price(30, 125, 75)));
    }

    [Theory]
    [InlineData("2026-12-31", 125.0)]
    [InlineData("2027-01-01", 135.0)]
    [InlineData("2027-06-30", 135.0)]
    [InlineData("2027-07-01", 140.0)]
    public void The_price_of_the_work_date_counts(string day, double expected)
    {
        ServicePrice[] prices = [Price(60, 140, null, "2027-07-01"), Price(60, 125, null), Price(60, 135, null, "2027-01-01")];
        Assert.Equal((decimal)expected, Charge.Suggest(ChargeBasis.Hourly, 60, prices, DateOnly.Parse(day)));
    }

    [Fact]
    public void Prices_that_were_not_loaded_fail_instead_of_giving_no_amount() =>
        Assert.Throws<InvalidOperationException>(() => Charge.Suggest(ChargeBasis.Hourly, 60, [], new DateOnly(2026, 12, 1)));

    [Theory]
    [InlineData(ActivitySource.Mail, null, null)]
    [InlineData(ActivitySource.Mail, 11, 11.0)]
    [InlineData(ActivitySource.Desktop, 50, 50.0)]
    [InlineData(ActivitySource.Browser, null, null)]
    public void Minutes_are_measured_or_unknown_never_made_up(ActivitySource source, int? minutes, double? expected)
    {
        var start = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var activity = new ActivityEvent { Source = source, StartedAt = start, EndedAt = minutes is { } m ? start.AddMinutes(m) : null, Title = "Aangifte IB 2025" };
        Assert.Equal(expected, ActivityService.MeasuredMinutes(activity));
    }
}
