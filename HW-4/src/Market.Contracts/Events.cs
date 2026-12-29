using System.Text.Json;
using System.Text.Json.Serialization;

namespace Market.Contracts;

public interface IIntegrationEvent
{
    Guid MessageId { get; }
    void Validate();
}

public sealed record PaymentRequested(
    [property: JsonRequired] Guid MessageId,
    [property: JsonRequired] Guid OrderId,
    [property: JsonRequired] Guid UserId,
    [property: JsonRequired] long AmountMinor) : IIntegrationEvent
{
    public void Validate()
    {
        EventRules.Identifiers(MessageId, OrderId, UserId);
        if (AmountMinor <= 0 || AmountMinor > Money.MaximumMinor)
        {
            throw new ArgumentException("Invalid payment amount.");
        }
    }
}

public sealed record PaymentCompleted(
    [property: JsonRequired] Guid MessageId,
    [property: JsonRequired] Guid OrderId,
    [property: JsonRequired] Guid UserId,
    [property: JsonRequired] long AmountMinor,
    [property: JsonRequired] bool Succeeded,
    string? FailureReason) : IIntegrationEvent
{
    public void Validate()
    {
        EventRules.Identifiers(MessageId, OrderId, UserId);
        if (AmountMinor <= 0 || AmountMinor > Money.MaximumMinor)
        {
            throw new ArgumentException("Invalid payment result.");
        }

        if (Succeeded && FailureReason != null)
        {
            throw new ArgumentException("Invalid payment result.");
        }

        if (!Succeeded && FailureReason != "AccountNotFound" && FailureReason != "InsufficientFunds")
        {
            throw new ArgumentException("Invalid payment result.");
        }
    }
}

internal static class EventRules
{
    public static void Identifiers(params Guid[] ids)
    {
        foreach (Guid id in ids)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Empty event identifier.");
            }
        }
    }
}

public static class EventJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };
}

public static class Queues
{
    public const string PaymentRequests = "market.payment-requests.v1";
    public const string PaymentResults = "market.payment-results.v1";
}
