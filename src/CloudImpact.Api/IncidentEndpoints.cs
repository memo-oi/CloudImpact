using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CloudImpact.Core;
using Npgsql;

internal static class IncidentEndpoints
{
    internal record Request(string EventId, string ResourceId, string TopologyVersion, string ObservedAt);
    internal record Incident(string EventId, string ResourceId, string TopologyVersion, DateTime ObservedAt,
        string Status,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Impact[]? Impacts,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorCode);

    public static void MapIncidents(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/incidents").WithTags("Incidents");
        group.MapPost("", Create).Produces<Incident>(202).Produces<Incident>()
            .Produces(400).Produces(404).Produces<Incident>(409);
        group.MapGet("/{eventId}", async (string eventId, NpgsqlDataSource db, CancellationToken ct) =>
            await Find(db, eventId, ct) is { } incident ? Results.Ok(incident) : Results.NotFound())
            .Produces<Incident>().Produces(404);
    }

    private static bool ValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && !id.Contains('\0');

    private static async Task<IResult> Create(Request input, NpgsqlDataSource db, CancellationToken ct)
    {
        if (!ValidId(input.EventId) || !Regex.IsMatch(input.EventId, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,255}\z")
            || !ValidId(input.ResourceId) || !ValidId(input.TopologyVersion)
            || input.ObservedAt is null
            || !Regex.IsMatch(input.ObservedAt, @"T.*(Z|[+-][0-9]{2}:[0-9]{2})\z")
            || !JsonSerializer.SerializeToElement(input.ObservedAt).TryGetDateTimeOffset(out var time))
            return Results.BadRequest();

        // PostgreSQL stores timestamps at microsecond precision.
        var utc = time.UtcDateTime.AddTicks(-(time.Ticks % 10));
        await using var insert = db.CreateCommand("""
            WITH created AS (
                INSERT INTO incidents(event_id, resource_id, version, observed_at)
                SELECT $1, id, version, $4 FROM resources WHERE id = $2 AND version = $3
                ON CONFLICT (event_id) DO NOTHING
                RETURNING event_id, resource_id, version, observed_at
            )
            INSERT INTO outbox(event_id, destination, type, payload)
            SELECT event_id, 'resource-down', 'ResourceDown.v1',
                   jsonb_build_object('eventId', event_id, 'resourceId', resource_id,
                                      'topologyVersion', version,
                                      'observedAt', to_char(observed_at AT TIME ZONE 'UTC',
                                                            'YYYY-MM-DD"T"HH24:MI:SS.US"Z"'))
            FROM created
            """);
        insert.Parameters.AddWithValue(input.EventId);
        insert.Parameters.AddWithValue(input.ResourceId);
        insert.Parameters.AddWithValue(input.TopologyVersion);
        insert.Parameters.AddWithValue(utc);
        if (await insert.ExecuteNonQueryAsync(ct) == 1)
            return Results.Accepted($"/api/v1/incidents/{input.EventId}",
                new Incident(input.EventId, input.ResourceId, input.TopologyVersion, utc, "Pending", null, null));

        // A separate statement sees the winning transaction after a concurrent insert.
        var existing = await Find(db, input.EventId, ct);
        if (existing is null) return Results.NotFound();
        return existing.ResourceId == input.ResourceId && existing.TopologyVersion == input.TopologyVersion
            && existing.ObservedAt == utc ? Results.Ok(existing) : Results.Conflict(existing);
    }

    private static async Task<Incident?> Find(NpgsqlDataSource db, string id, CancellationToken ct)
    {
        await using var query = db.CreateCommand("""
            SELECT i.resource_id, i.version, i.observed_at, i.status, p.path
            FROM incidents i LEFT JOIN impacts p ON p.event_id = i.event_id AND i.status = 'Completed'
            WHERE i.event_id = $1 ORDER BY p.hops, p.service_id COLLATE "C"
            """);
        query.Parameters.AddWithValue(id);
        await using var reader = await query.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var status = reader.GetString(3);
        var incident = new Incident(id, reader.GetString(0), reader.GetString(1), reader.GetDateTime(2),
            status, null, status == "Failed" ? "PROCESSING_FAILED" : null);
        if (status != "Completed") return incident;

        var impacts = new List<Impact>();
        do
        {
            if (!reader.IsDBNull(4)) impacts.Add(new Impact(reader.GetFieldValue<string[]>(4)));
        } while (await reader.ReadAsync(ct));
        return incident with { Impacts = impacts.ToArray() };
    }
}
