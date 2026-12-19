namespace PaymentsService.Infrastructure;

public static class PaymentsSchema
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS accounts (
            user_id uuid PRIMARY KEY CHECK (user_id <> '00000000-0000-0000-0000-000000000000'),
            balance_minor bigint NOT NULL DEFAULT 0 CHECK (balance_minor BETWEEN 0 AND 100000000000)
        );
        CREATE TABLE IF NOT EXISTS topups (
            user_id uuid NOT NULL REFERENCES accounts(user_id),
            request_id uuid NOT NULL,
            amount_minor bigint NOT NULL CHECK (amount_minor BETWEEN 1 AND 100000000000),
            balance_after_minor bigint NOT NULL CHECK (balance_after_minor BETWEEN 0 AND 100000000000),
            created_at timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY (user_id, request_id)
        );
        CREATE TABLE IF NOT EXISTS payments (
            order_id uuid PRIMARY KEY,
            user_id uuid NOT NULL,
            amount_minor bigint NOT NULL CHECK (amount_minor BETWEEN 1 AND 100000000000),
            succeeded boolean NOT NULL,
            failure_reason text,
            created_at timestamptz NOT NULL DEFAULT now(),
            CHECK ((succeeded AND failure_reason IS NULL) OR
                (NOT succeeded AND failure_reason IS NOT NULL AND failure_reason IN ('AccountNotFound','InsufficientFunds')))
        );
        """;
}
