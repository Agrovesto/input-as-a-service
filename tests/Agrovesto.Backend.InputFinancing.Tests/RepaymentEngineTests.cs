using Agrovesto.Backend.Core.Models.Businesses.Input;
using Agrovesto.Backend.Infrastructure.Logic.Services;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class RepaymentEngineTests
{
    private readonly RepaymentEngine _engine = new();

    [Fact]
    public void GenerateSchedule_CreatesMonthlyInstallmentsAndPreservesTotalAmount()
    {
        var startDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var schedule = _engine.GenerateSchedule(new RepaymentEngineRequest
        {
            Duration = 3,
            Frequency = RepaymentFrequency.Monthly,
            StartDate = startDate,
            GracePeriod = startDate.AddMonths(2),
            TotalAmount = 100m
        });

        Assert.Equal(3, schedule.Count);
        Assert.Equal(startDate.AddMonths(1), schedule[0].DueDate);
        Assert.Equal(startDate.AddMonths(2), schedule[1].DueDate);
        Assert.Equal(startDate.AddMonths(3), schedule[2].DueDate);
        Assert.Equal(100m, schedule.Sum(item => item.Amount));
        Assert.All(schedule.Take(2), item => Assert.True(item.IsWithinGracePeriod));
        Assert.False(schedule[2].IsWithinGracePeriod);
    }

    [Theory]
    [InlineData(RepaymentFrequency.Daily, 1)]
    [InlineData(RepaymentFrequency.Weekly, 7)]
    public void GenerateSchedule_UsesFrequencyInterval(RepaymentFrequency frequency, int expectedDays)
    {
        var startDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var schedule = _engine.GenerateSchedule(new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = frequency,
            StartDate = startDate,
            TotalAmount = 10m
        });

        Assert.Equal(startDate.AddDays(expectedDays), schedule[0].DueDate);
    }

    [Fact]
    public void GenerateSchedule_RejectsZeroDuration()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            _engine.GenerateSchedule(new RepaymentEngineRequest
            {
                Duration = 0,
                Frequency = RepaymentFrequency.Monthly,
                StartDate = DateTimeOffset.UtcNow,
                TotalAmount = 10m
            }));

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void GenerateSchedule_RequiresStartDateAndFrequency()
    {
        var missingStartDate = new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = RepaymentFrequency.Monthly,
            TotalAmount = 10m
        };
        var missingStartDateException = Assert.Throws<ArgumentException>(() =>
            _engine.GenerateSchedule(missingStartDate));
        Assert.Equal("request", missingStartDateException.ParamName);

        var missingFrequency = new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = RepaymentFrequency.NA,
            StartDate = DateTimeOffset.UtcNow,
            TotalAmount = 10m
        };
        var missingFrequencyException = Assert.Throws<ArgumentOutOfRangeException>(() =>
            _engine.GenerateSchedule(missingFrequency));
        Assert.Equal("request", missingFrequencyException.ParamName);
    }
    [Fact]
    public void GenerateSchedule_RejectsNegativeTotalAmount()
    {
        var request = new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = RepaymentFrequency.Monthly,
            StartDate = DateTimeOffset.UtcNow,
            TotalAmount = -1m
        };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            _engine.GenerateSchedule(request));

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void GenerateSchedule_RejectsNullRequest()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            _engine.GenerateSchedule(null!));

        Assert.Equal("request", exception.ParamName);
    }

    [Theory]
    [InlineData(RepaymentFrequency.Quarterly, 3)]
    [InlineData(RepaymentFrequency.Yearly, 12)]
    public void GenerateSchedule_UsesLongerFrequencyIntervals(
        RepaymentFrequency frequency,
        int expectedMonths)
    {
        var startDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var schedule = _engine.GenerateSchedule(new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = frequency,
            StartDate = startDate,
            TotalAmount = 10m
        });

        Assert.Equal(startDate.AddMonths(expectedMonths), schedule[0].DueDate);
    }

    [Fact]
    public void GenerateSchedule_RejectsUnsupportedFrequency()
    {
        var request = new RepaymentEngineRequest
        {
            Duration = 1,
            Frequency = (RepaymentFrequency)999,
            StartDate = DateTimeOffset.UtcNow,
            TotalAmount = 10m
        };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            _engine.GenerateSchedule(request));

        Assert.Equal("frequency", exception.ParamName);
    }

}
