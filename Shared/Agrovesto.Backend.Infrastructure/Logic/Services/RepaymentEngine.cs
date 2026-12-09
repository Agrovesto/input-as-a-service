using Agrovesto.Backend.Core.Models.Businesses.Input;
using Agrovesto.Backend.Infrastructure.Entities.Businesses;

namespace Agrovesto.Backend.Infrastructure.Logic.Services
{
    public interface IRepaymentEngine
    {
        List<RepaymentSchedule> GenerateSchedule(RepaymentEngineRequest request);
    }

    public class RepaymentEngine : IRepaymentEngine
    {
        public List<RepaymentSchedule> GenerateSchedule(RepaymentEngineRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.Duration <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request.Duration),
                    "Repayment duration must be greater than zero.");
            }

            if (!request.StartDate.HasValue)
            {
                throw new ArgumentException("A repayment start date is required.", nameof(request.StartDate));
            }

            if (request.TotalAmount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request.TotalAmount),
                    "Repayment amount cannot be negative.");
            }

            if (request.Frequency == RepaymentFrequency.NA)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request.Frequency),
                    "A repayment frequency must be selected.");
            }

            var schedule = new List<RepaymentSchedule>(request.Duration);
            var amountPerInstallment = request.TotalAmount / request.Duration;
            var allocatedAmount = 0m;
            var currentDate = request.StartDate.Value;

            for (var installmentNumber = 1; installmentNumber <= request.Duration; installmentNumber++)
            {
                currentDate = AddFrequency(currentDate, request.Frequency);
                var amount = installmentNumber == request.Duration
                    ? request.TotalAmount - allocatedAmount
                    : amountPerInstallment;
                allocatedAmount += amount;

                schedule.Add(new RepaymentSchedule
                {
                    InstallmentNumber = installmentNumber,
                    DueDate = currentDate,
                    Amount = amount,
                    IsWithinGracePeriod = request.GracePeriod.HasValue && currentDate <= request.GracePeriod.Value
                });
            }

            return schedule;
        }

        private static DateTimeOffset AddFrequency(DateTimeOffset date, RepaymentFrequency frequency) => frequency switch
        {
            RepaymentFrequency.Daily => date.AddDays(1),
            RepaymentFrequency.Weekly => date.AddDays(7),
            RepaymentFrequency.Monthly => date.AddMonths(1),
            RepaymentFrequency.Quarterly => date.AddMonths(3),
            RepaymentFrequency.Yearly => date.AddYears(1),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unsupported repayment frequency.")
        };
    }
}
