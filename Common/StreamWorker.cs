using Dapper;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Text.Json;

namespace Common;

public abstract class StreamWorker<T>(string input, string output, ILogger logger) : BackgroundService
    where T : class
{
    protected abstract void Handle(string messageId, T message);

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        await Task.Yield();
        var address = Environment.GetEnvironmentVariable("REDIS") ?? "localhost:6379";
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var connection = await ConnectionMultiplexer.ConnectAsync(address);
                var broker = connection.GetDatabase();
                try
                {
                    await broker.StreamCreateConsumerGroupAsync(input, "workers", "0-0", true);
                }
                catch (RedisServerException ex) when (ex.Message.StartsWith("BUSYGROUP"))
                {
                    logger.LogInformation("Группа {Stream} уже создана", input);
                }

                while (!token.IsCancellationRequested)
                {
                    await Publish(broker);
                    var entries = await broker.StreamReadGroupAsync(input, "workers", "main", "0-0", 25);
                    if (entries.Length == 0)
                        entries = await broker.StreamReadGroupAsync(input, "workers", "main", ">", 25);

                    foreach (var entry in entries)
                    {
                        var message = JsonSerializer.Deserialize<T>(entry["body"].ToString());
                        Handle(entry["id"].ToString(), message!);
                        await broker.StreamAcknowledgeAsync(input, "workers", entry.Id);
                    }
                    if (entries.Length == 0)
                        await Task.Delay(150, token);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Ошибка обработки {Stream}. Повтор через 2 секунды", input);
                await Task.Delay(2000, token);
            }
        }
    }

    private async Task Publish(IDatabase broker)
    {
        using var db = Database.Open();
        var rows = db.Query<(string Id, string Payload)>(
            "SELECT id, payload FROM outbox WHERE sent = 0 ORDER BY rowid LIMIT 25");
        foreach (var row in rows)
        {
            await broker.StreamAddAsync(output, new NameValueEntry[]
            {
                new("id", row.Id), new("body", row.Payload)
            });
            db.Execute("UPDATE outbox SET sent = 1 WHERE id = @id", new { id = row.Id });
        }
    }
}
