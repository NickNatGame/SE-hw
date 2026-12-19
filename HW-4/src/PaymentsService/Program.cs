using Market.Contracts;
using Market.Infrastructure;
using Market.Infrastructure.Database;
using Npgsql;
using PaymentsService.Application;
using PaymentsService.Infrastructure;

namespace PaymentsService;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddMarketService<PaymentRequested, PaymentRequestHandler>(
            builder.Configuration, Queues.PaymentRequests, Queues.PaymentResults);
        builder.Services.AddSingleton<AccountService>();

        var app = builder.Build();
        await Schema.InitializeAsync(app.Services.GetRequiredService<NpgsqlDataSource>(), PaymentsSchema.Sql);
        app.MapMarketApi();

        app.Run();
    }
}
