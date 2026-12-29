namespace Market.Tests;

public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MARKET_INTEGRATION") != "1")
            Skip = "Set MARKET_INTEGRATION=1 and start Docker Compose. See README.";
    }
}
