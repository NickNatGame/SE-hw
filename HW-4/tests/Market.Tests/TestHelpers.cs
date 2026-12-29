using Market.Contracts;
using Market.Infrastructure.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Market.Tests;

internal static class TestHelpers
{
    public static async Task Eventually(Func<Task<bool>> condition, int seconds = 60)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            if (await condition()) return;
            await Task.Delay(100);
        }
        Assert.Fail($"Condition did not become true in {seconds} seconds.");
    }

    public static async Task<long> Count(NpgsqlDataSource source, string sql, Guid id)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddWithValue("id", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public static async Task WithWorkers<T>(NpgsqlDataSource source, IInboxHandler<T> handler, Func<Task> test, int count = 4)
        where T : IIntegrationEvent
    {
        var workers = Enumerable.Range(0, count).Select(_ => new InboxWorker<T>(source, handler,
            NullLogger<InboxWorker<T>>.Instance)).ToArray();
        try
        {
            foreach (var worker in workers) await worker.StartAsync(default);
            await test();
        }
        finally
        {
            foreach (var worker in workers)
            {
                await worker.StopAsync(default);
                worker.Dispose();
            }
        }
    }
}
