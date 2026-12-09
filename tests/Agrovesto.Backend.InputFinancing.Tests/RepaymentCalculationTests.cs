using Agrovesto.Backend.Infrastructure.Entities.Businesses;
using Agrovesto.Backend.Infrastructure.Logic.Services;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class RepaymentCalculationTests
{
    [Fact]
    public void Allocation_AppliesPaymentToPenaltyThenInterestThenPrincipal()
    {
        var allocation = new RepaymentAllocationEngine().Allocate(
            paymentAmount: 75m,
            outstandingPenalty: 10m,
            outstandingInterest: 15m,
            outstandingPrincipal: 100m);

        Assert.Equal(10m, allocation.PenaltyPortion);
        Assert.Equal(15m, allocation.InterestPortion);
        Assert.Equal(50m, allocation.PrincipalPortion);
    }

    [Fact]
    public void PenaltyEngine_RespectsGracePeriodAndMaximumCap()
    {
        var dueDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var policy = new PenaltyPolicy
        {
            GracePeriodDays = 3,
            FlatFee = 5m,
            DailyInterestRate = 0.01m,
            MaxPenaltyCap = 5m
        };
        var schedule = new RepaymentSchedule
        {
            DueDate = dueDate,
            Amount = 100m
        };
        var engine = new PenaltyEngine();

        Assert.Equal(0m, engine.CalculatePenalty(policy, schedule, dueDate.AddDays(3)));
        Assert.Equal(5m, engine.CalculatePenalty(policy, schedule, dueDate.AddDays(10)));
    }
}
