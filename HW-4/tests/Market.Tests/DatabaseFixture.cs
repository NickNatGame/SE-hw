using Market.Infrastructure.Database;
using Npgsql;
using OrdersService.Infrastructure;
using PaymentsService.Infrastructure;

namespace Market.Tests;

[CollectionDefinition("Database")]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>;

public sealed class DatabaseFixture : IAsyncLifetime
{
    public NpgsqlDataSource Payments { get; private set; } = null!;
    public NpgsqlDataSource Orders { get; private set; } = null!;
    private readonly string _schema = "tests_" + Guid.NewGuid().ToString("N");
    private readonly List<NpgsqlDataSource> _sources = [];

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("MARKET_INTEGRATION") != "1") return;
        Payments = await CreateAsync(Environment.GetEnvironmentVariable("MARKET_PAYMENTS_DB") ??
            "Host=localhost;Port=5542;Database=payments;Username=payments;Password=payments-local-password", PaymentsSchema.Sql);
        Orders = await CreateAsync(Environment.GetEnvironmentVariable("MARKET_ORDERS_DB") ??
            "Host=localhost;Port=5541;Database=orders;Username=orders;Password=orders-local-password", OrdersSchema.Sql);
    }

    private async Task<NpgsqlDataSource> CreateAsync(string connectionString, string ddl)
    {
        var source = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = _schema,
            MaxPoolSize = 20,
            Timeout = 60,
            CommandTimeout = 60
        }.ConnectionString);
        try
        {
            await using var command = source.CreateCommand($"CREATE SCHEMA {_schema}");
            await command.ExecuteNonQueryAsync();
            _sources.Add(source);
            await Schema.InitializeAsync(source, ddl);
            return source;
        }
        catch
        {
            if (!_sources.Contains(source)) await source.DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        foreach (var source in _sources)
        {
            await using var command = source.CreateCommand($"DROP SCHEMA {_schema} CASCADE");
            await command.ExecuteNonQueryAsync();
            await source.DisposeAsync();
        }
    }
}
