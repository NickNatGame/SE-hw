using Market.Contracts;
using Market.Infrastructure.Http;
using Market.Infrastructure.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Market.Infrastructure;

public static class ServiceSetup
{
    public static IServiceCollection AddMarketService<TEvent, THandler>(this IServiceCollection services,
        IConfiguration configuration, string incomingQueue, string outgoingQueue)
        where TEvent : IIntegrationEvent
        where THandler : class, IInboxHandler<TEvent>
    {
        string? connectionString = configuration.GetConnectionString("Database");
        if (connectionString == null)
        {
            throw new InvalidOperationException("ConnectionStrings:Database is required.");
        }

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<RabbitConnection>();
        services.AddSingleton(new MessagingRoute(incomingQueue, outgoingQueue));
        services.AddSingleton<Inbox<TEvent>>();
        services.AddSingleton<IInboxHandler<TEvent>, THandler>();
        services.AddHostedService<RabbitSubscriber<TEvent>>();
        services.AddHostedService<InboxWorker<TEvent>>();
        services.AddHostedService<OutboxWorker>();

        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails();
        services.AddControllers();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
        return services;
    }

    public static void MapMarketApi(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseSwagger();
        app.UseSwaggerUI(options => options.SwaggerEndpoint("v1/swagger.json", "ВышМаркет API v1"));
        app.MapControllers();
        app.MapHealthChecks("/health/ready");
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    }
}

internal sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly NpgsqlDataSource _dataSource;

    public DatabaseHealthCheck(NpgsqlDataSource source)
    {
        _dataSource = source;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var command = _dataSource.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception error)
        {
            return HealthCheckResult.Unhealthy("Database unavailable", error);
        }
    }
}
