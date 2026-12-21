using Confluent.Kafka;
using Npgsql;

namespace CloudImpact.Worker;

public sealed class OutboxRelay(NpgsqlDataSource db, IProducer<string, string> producer,
    ILogger<OutboxRelay> log) : BackgroundService
{
    private record Entry(long Id, string EventId, string ResourceId, string Payload);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var batch = await ReadPending(ct);
                foreach (var entry in batch)
                    await Publish(entry, ct);
                if (batch.Count > 0) continue;
            }
            catch (Exception ex) when (ex is KafkaException or NpgsqlException or TimeoutException)
            {
                log.LogWarning(ex, "Relay failed, retrying pending messages");
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    // Single relay. Release the database connection before waiting for Kafka.
    private async Task<List<Entry>> ReadPending(CancellationToken ct)
    {
        await using var query = db.CreateCommand("""
            SELECT message_id, event_id, payload->>'resourceId', payload
            FROM outbox
            WHERE sent_at IS NULL AND destination = 'resource-down' AND type = 'ResourceDown.v1'
            ORDER BY message_id LIMIT 10
            """);
        await using var rows = await query.ExecuteReaderAsync(ct);
        var batch = new List<Entry>();
        while (await rows.ReadAsync(ct))
            batch.Add(new(rows.GetInt64(0), rows.GetString(1), rows.GetString(2), rows.GetString(3)));
        return batch;
    }

    private async Task Publish(Entry entry, CancellationToken ct)
    {
        await using var attempt = db.CreateCommand("""
            UPDATE outbox SET attempts = attempts + 1 WHERE message_id = $1 AND sent_at IS NULL
            """);
        attempt.Parameters.AddWithValue(entry.Id);
        if (await attempt.ExecuteNonQueryAsync(ct) == 0) return;

        var result = await producer.ProduceAsync("resource-down.v1",
            new Message<string, string> { Key = entry.ResourceId, Value = entry.Payload }, ct);
        if (result.Status != PersistenceStatus.Persisted)
            throw new KafkaException(new Error(ErrorCode.Local_MsgTimedOut, "Delivery unconfirmed"));

        await using var mark = db.CreateCommand("""
            UPDATE outbox SET sent_at = now() WHERE message_id = $1 AND sent_at IS NULL
            """);
        mark.Parameters.AddWithValue(entry.Id);
        await mark.ExecuteNonQueryAsync(ct);
        log.LogInformation("Sent eventId={EventId} partition={Partition} offset={Offset}",
            entry.EventId, result.Partition.Value, result.Offset.Value);
    }
}
