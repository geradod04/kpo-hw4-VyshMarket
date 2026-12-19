using Common;
using Dapper;

class ResultWorker(ILogger<ResultWorker> logger)
    : StreamWorker<PaymentResult>("payment-results", "payment-requests", logger)
{
    protected override void Handle(string messageId, PaymentResult result)
    {
        using var db = Database.Open();
        db.Execute("""
            UPDATE orders SET status = @status, reason = @Reason
            WHERE id = @OrderId AND status = 'NEW'
            """, new { status = result.Paid ? "FINISHED" : "CANCELLED", result.Reason, result.OrderId });
    }
}
