using Common;
using Dapper;

class PaymentWorker(ILogger<PaymentWorker> logger)
    : StreamWorker<PaymentRequest>("payment-requests", "payment-results", logger)
{
    protected override void Handle(string messageId, PaymentRequest request)
    {
        using var db = Database.Open();
        using var tx = db.BeginTransaction();
        var inserted = db.Execute("""
            INSERT INTO inbox(message_id, order_id) VALUES (@messageId, @OrderId)
            ON CONFLICT DO NOTHING
            """, new { messageId, request.OrderId }, tx);
        if (inserted == 0)
        {
            tx.Commit();
            return;
        }

        var paid = db.Execute("""
            UPDATE accounts SET balance = balance - @Amount
            WHERE user_id = @UserId AND balance >= @Amount AND @Amount > 0
            """, request, tx) == 1;
        string? reason = null;
        if (!paid)
        {
            var exists = db.ExecuteScalar<int>("SELECT COUNT(*) FROM accounts WHERE user_id = @UserId",
                request, tx);
            reason = exists == 0 ? "ACCOUNT_NOT_FOUND" : "INSUFFICIENT_FUNDS";
        }
        Database.Enqueue(tx, new PaymentResult(request.OrderId, paid, reason));
        tx.Commit();
    }
}
