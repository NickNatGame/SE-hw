namespace OrdersService.Infrastructure;

public static class OrdersSchema
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY,
            user_id uuid NOT NULL CHECK (user_id <> '00000000-0000-0000-0000-000000000000'),
            request_id uuid NOT NULL,
            amount_minor bigint NOT NULL CHECK (amount_minor BETWEEN 1 AND 100000000000),
            description varchar(1000) NOT NULL CHECK (length(trim(description)) > 0),
            status varchar(16) NOT NULL CHECK (status IN ('NEW','FINISHED','CANCELLED')),
            failure_reason text,
            created_at timestamptz NOT NULL DEFAULT now(),
            UNIQUE (user_id, request_id)
        );
        CREATE INDEX IF NOT EXISTS ix_orders_user ON orders(user_id, created_at DESC, id);
        """;
}
