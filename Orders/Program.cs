using Common;
using Dapper;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHostedService<ResultWorker>();
var app = builder.Build();

Database.Initialize("""
    CREATE TABLE IF NOT EXISTS orders (
        id TEXT PRIMARY KEY,
        user_id INTEGER NOT NULL,
        description TEXT NOT NULL,
        amount INTEGER NOT NULL CHECK(amount > 0),
        status TEXT NOT NULL DEFAULT 'NEW',
        reason TEXT
    );
    CREATE INDEX IF NOT EXISTS user_orders ON orders(user_id);
    """);

app.MapPost("/orders", (long user_id, CreateOrder request) =>
{
    if (user_id <= 0 || request.Amount <= 0 || string.IsNullOrWhiteSpace(request.Description)
        || request.Description.Length > 300)
        return Results.BadRequest("Проверьте пользователя, сумму и описание заказа");

    var id = Guid.NewGuid().ToString();
    using var db = Database.Open();
    using var tx = db.BeginTransaction();
    db.Execute("""
        INSERT INTO orders (id, user_id, amount, description)
        VALUES (@id, @user_id, @Amount, @Description)
        """, new { id, user_id, request.Amount, request.Description }, tx);
    Database.Enqueue(tx, new PaymentRequest(id, user_id, request.Amount));
    tx.Commit();
    return Results.Accepted($"/orders/{id}?user_id={user_id}", new { id, status = "NEW" });
});

app.MapGet("/orders", (long user_id) =>
{
    if (user_id <= 0) return Results.BadRequest("Неверный user_id");
    using var db = Database.Open();
    return Results.Ok(db.Query("SELECT * FROM orders WHERE user_id = @user_id ORDER BY rowid DESC",
        new { user_id }));
});

app.MapGet("/orders/{id}", (string id, long user_id) =>
{
    if (user_id <= 0) return Results.BadRequest("Неверный user_id");
    using var db = Database.Open();
    object? order = db.QuerySingleOrDefault("SELECT * FROM orders WHERE id = @id AND user_id = @user_id",
        new { id, user_id });
    return order is null ? Results.NotFound("Заказ не найден") : Results.Ok(order);
});

app.Run();

record CreateOrder(long Amount, string? Description);
