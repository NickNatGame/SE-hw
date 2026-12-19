using Market.Contracts;
using Npgsql;

namespace Market.Infrastructure.Messaging;

public interface IInboxHandler<in T> where T : IIntegrationEvent
{
    Task HandleAsync(T message, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct);
}

public sealed class InvalidMessageException : Exception
{
    public InvalidMessageException(string message) : base(message)
    {
    }
}

public sealed record MessagingRoute(string IncomingQueue, string OutgoingQueue);
