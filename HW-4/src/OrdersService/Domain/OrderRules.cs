using Market.Contracts;

namespace OrdersService.Domain;

public static class OrderRules
{
    public const string New = "NEW";
    public const string Finished = "FINISHED";
    public const string Cancelled = "CANCELLED";

    public static string Description(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1000)
        {
            throw new ArgumentException("Описание заказа должно содержать от 1 до 1000 символов.");
        }

        return value;
    }

    public static string FinalStatus(PaymentCompleted result)
    {
        result.Validate();
        if (result.Succeeded)
        {
            return Finished;
        }

        return Cancelled;
    }
}
