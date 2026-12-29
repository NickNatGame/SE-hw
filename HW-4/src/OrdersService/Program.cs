using Market.Contracts;
using Market.Infrastructure;
using Market.Infrastructure.Database;
using Npgsql;
using OrdersService.Application;
using OrdersService.Infrastructure;

namespace OrdersService;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddMarketService<PaymentCompleted, PaymentResultHandler>(
            builder.Configuration, Queues.PaymentResults, Queues.PaymentRequests);
        builder.Services.AddSingleton<OrderService>();

        var app = builder.Build();

        await Schema.InitializeAsync(app.Services.GetRequiredService<NpgsqlDataSource>(), OrdersSchema.Sql);
        app.MapMarketApi();

        app.Run();
    }
}
