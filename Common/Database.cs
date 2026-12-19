using Dapper;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Common;

public record PaymentRequest(string OrderId, long UserId, long Amount);
public record PaymentResult(string OrderId, bool Paid, string? Reason);

public static class Database
{
    public static SqliteConnection Open()
    {
        var path = Environment.GetEnvironmentVariable("DB_PATH") ?? "market.db";
        var connection = new SqliteConnection($"Data Source={path};Default Timeout=15");
        connection.Open();
        return connection;
    }

    public static void Initialize(string schema)
    {
        using var db = Open();
        db.Execute("PRAGMA journal_mode=WAL");
        db.Execute("""
            CREATE TABLE IF NOT EXISTS outbox (
                id TEXT PRIMARY KEY,
                payload TEXT NOT NULL,
                sent INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS unsent ON outbox(sent);
            """);
        db.Execute(schema);
    }

    public static void Enqueue(SqliteTransaction tx, object message)
    {
        tx.Connection!.Execute("INSERT INTO outbox(id, payload) VALUES (@id, @payload)",
            new { id = Guid.NewGuid().ToString(), payload = JsonSerializer.Serialize(message) }, tx);
    }
}
