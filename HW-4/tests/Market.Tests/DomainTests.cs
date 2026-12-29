using Market.Contracts;
using OrdersService.Domain;
using PaymentsService.Domain;

namespace Market.Tests;

public sealed class DomainTests
{
    [Theory]
    [InlineData("0.01", 1L)]
    [InlineData("123.45", 12345L)]
    [InlineData("1000000000", Money.MaximumMinor)]
    public void MoneyRoundTripsWithoutFloatingPoint(string value, long minor)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(minor, Money.ToMinor(amount));
        Assert.Equal(amount, Money.FromMinor(minor));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.001")]
    [InlineData("1000000000.01")]
    [InlineData("79228162514264337593543950335")]
    public void InvalidMoneyIsRejectedBeforeConversion(string value)
        => Assert.Throws<ArgumentException>(() => Money.ToMinor(decimal.Parse(value,
            System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(null, 100, false, "AccountNotFound")]
    [InlineData(0L, 100, false, "InsufficientFunds")]
    [InlineData(99L, 100, false, "InsufficientFunds")]
    [InlineData(100L, 100, true, null)]
    [InlineData(101L, 100, true, null)]
    public void PaymentDecisionHandlesBoundaryBalances(long? balance, long amount, bool success, string? reason)
        => Assert.Equal(new PaymentDecision(success, reason), PaymentDecision.Decide(balance, amount));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyDescriptionIsRejected(string? description)
        => Assert.Throws<ArgumentException>(() => OrderRules.Description(description));

    [Fact]
    public void DescriptionHasARealLengthLimit()
    {
        Assert.Equal("Книга", OrderRules.Description(" Книга "));
        Assert.Equal(1000, OrderRules.Description(new string('x', 1000)).Length);
        Assert.Throws<ArgumentException>(() => OrderRules.Description(new string('x', 1001)));
    }

    [Fact]
    public void EventsRejectMissingIdentifiersAndInconsistentResults()
    {
        Assert.Throws<ArgumentException>(() => new PaymentRequested(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 100).Validate());
        Assert.Throws<ArgumentException>(() => Result(true, "InsufficientFunds").Validate());
        Assert.Throws<ArgumentException>(() => Result(false, null).Validate());
        Assert.Throws<ArgumentException>(() => Result(false, "anything").Validate());
        Assert.Equal("FINISHED", OrderRules.FinalStatus(Result(true, null)));
        Assert.Equal("CANCELLED", OrderRules.FinalStatus(Result(false, "AccountNotFound")));
    }

    private static PaymentCompleted Result(bool success, string? reason)
        => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100, success, reason);

    [Fact]
    public void EventJsonRequiresExplicitResultAndRejectsUnknownFields()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Result(false, "InsufficientFunds"), EventJson.Options);
        var missing = json.Replace("\"succeeded\":false,", "");
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<PaymentCompleted>(missing, EventJson.Options));
        var unknown = json.Replace("\"succeeded\":false", "\"succeeded\":false,\"unexpected\":1");
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<PaymentCompleted>(unknown, EventJson.Options));
    }
}
