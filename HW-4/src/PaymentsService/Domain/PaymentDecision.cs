using Market.Contracts;

namespace PaymentsService.Domain;

public sealed record PaymentDecision(bool Succeeded, string? FailureReason)
{
    public static PaymentDecision Decide(long? balanceMinor, long amountMinor)
    {
        if (amountMinor is <= 0 or > Money.MaximumMinor) throw new ArgumentException("Invalid amount.");
        if (balanceMinor is < 0 or > Money.MaximumMinor) throw new ArgumentException("Invalid balance.");
        return balanceMinor is null ? new(false, "AccountNotFound")
            : balanceMinor < amountMinor ? new(false, "InsufficientFunds") : new(true, null);
    }
}
