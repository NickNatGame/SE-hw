namespace Market.Contracts;

/// <summary>RUB only. Integer kopecks in storage; decimal at the HTTP boundary.</summary>
public static class Money
{
    public const decimal Maximum = 1_000_000_000m;
    public const long MaximumMinor = 100_000_000_000;

    public static long ToMinor(decimal amount)
    {
        if (amount <= 0 || amount > Maximum || decimal.Round(amount, 2) != amount)
            throw new ArgumentException($"Сумма должна быть от 0.01 до {Maximum} RUB, не более двух знаков после точки.");
        return checked((long)(amount * 100));
    }

    public static decimal FromMinor(long amount) => amount / 100m;
}
