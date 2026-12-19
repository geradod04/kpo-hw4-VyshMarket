using Common;
using Dapper;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHostedService<PaymentWorker>();
var app = builder.Build();

Database.Initialize("""
    CREATE TABLE IF NOT EXISTS accounts (
        user_id INTEGER PRIMARY KEY,
        balance INTEGER NOT NULL DEFAULT 0 CHECK(balance >= 0 AND typeof(balance) = 'integer')
    );
    CREATE TABLE IF NOT EXISTS inbox (
        message_id TEXT PRIMARY KEY,
        order_id TEXT NOT NULL UNIQUE
    );
    """);

app.MapPost("/accounts", (long user_id) =>
{
    if (user_id <= 0) return Results.BadRequest("Неверный user_id");
    using var db = Database.Open();
    var created = db.Execute("INSERT INTO accounts(user_id) VALUES (@user_id) ON CONFLICT DO NOTHING",
        new { user_id });
    if (created == 0) return Results.Conflict("Счёт уже существует");
    return Results.Created($"/accounts?user_id={user_id}", new { user_id, balance = 0 });
});

app.MapPost("/accounts/top-up", (long user_id, TopUp request) =>
{
    if (user_id <= 0 || request.Amount <= 0)
        return Results.BadRequest("user_id и сумма должны быть положительными");
    using var db = Database.Open();
    using var tx = db.BeginTransaction();
    var balance = db.QuerySingleOrDefault<long?>("""
        UPDATE accounts SET balance = balance + @Amount
        WHERE user_id = @user_id AND balance <= @limit
        RETURNING balance
        """, new { user_id, request.Amount, limit = long.MaxValue - request.Amount }, tx);
    if (balance is null)
    {
        var exists = db.ExecuteScalar<int>("SELECT COUNT(*) FROM accounts WHERE user_id = @user_id",
            new { user_id }, tx);
        if (exists == 0) return Results.NotFound("Счёт не найден");
        return Results.BadRequest("Превышен допустимый баланс");
    }
    tx.Commit();
    return Results.Ok(new { user_id, balance });
});

app.MapGet("/accounts", (long user_id) =>
{
    if (user_id <= 0) return Results.BadRequest("Неверный user_id");
    using var db = Database.Open();
    var balance = db.QuerySingleOrDefault<long?>("SELECT balance FROM accounts WHERE user_id = @user_id",
        new { user_id });
    if (balance is null) return Results.NotFound("Счёт не найден");
    return Results.Ok(new { user_id, balance });
});

app.Run();

record TopUp(long Amount);
