using Market.Contracts;

namespace PaymentsService.Domain;

public sealed record PaymentDecision(bool Succeeded, string? FailureReason)
{
    public static PaymentDecision Decide(long? balanceMinor, long amountMinor)
    {
        if (amountMinor <= 0 || amountMinor > Money.MaximumMinor)
        {
            throw new ArgumentException("Invalid amount.");
        }

        if (balanceMinor < 0 || balanceMinor > Money.MaximumMinor)
        {
            throw new ArgumentException("Invalid balance.");
        }

        if (balanceMinor == null)
        {
            return new PaymentDecision(false, "AccountNotFound");
        }

        if (balanceMinor < amountMinor)
        {
            return new PaymentDecision(false, "InsufficientFunds");
        }

        return new PaymentDecision(true, null);
    }
}
