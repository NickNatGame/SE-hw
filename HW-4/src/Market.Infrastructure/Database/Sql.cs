using Npgsql;

namespace Market.Infrastructure.Database;

public static class Sql
{
    public static NpgsqlCommand Command(this NpgsqlConnection connection, string sql,
        NpgsqlTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value ?? DBNull.Value);
        }

        return command;
    }
}
