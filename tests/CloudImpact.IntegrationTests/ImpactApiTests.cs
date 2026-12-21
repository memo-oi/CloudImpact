using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace CloudImpact.IntegrationTests;

public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("cloudimpact").Build();
    private readonly WebApplicationFactory<Program> factory = new();
    public HttpClient Client { get; private set; } = null!;
    public string ConnectionString => database.GetConnectionString();

    public async Task InitializeAsync()
    {
        await database.StartAsync();
        var connectionString = database.GetConnectionString();
        await using var db = NpgsqlDataSource.Create(connectionString);
        var seed = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "01-v1.sql"));
        seed += "\n" + await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "03-incidents.sql"));
        seed += "\n" + await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "04-outbox.sql"));
        // Check all scripts can run twice.
        for (int run = 0; run < 2; run++)
        {
            await using var command = db.CreateCommand(seed);
            await command.ExecuteNonQueryAsync();
        }

        foreach (var version in new[] { "v2", "cycle", "depth" })
        {
            var json = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", version + ".json"));
            await using var insert = db.CreateCommand("""
                WITH topology AS (
                    INSERT INTO topologies(version) VALUES ($1) RETURNING version
                ), nodes AS (
                    INSERT INTO resources(version,id,kind)
                    SELECT version, r->>'id', r->>'kind'
                    FROM topology, jsonb_array_elements($2::jsonb->'resources') r
                )
                INSERT INTO dependencies(version,from_id,to_id)
                SELECT version, d->>'fromId', d->>'toId'
                FROM topology, jsonb_array_elements($2::jsonb->'dependencies') d
                """);
            insert.Parameters.Add(new NpgsqlParameter<string> { TypedValue = version });
            insert.Parameters.Add(new NpgsqlParameter<string> { TypedValue = json });
            await insert.ExecuteNonQueryAsync();
        }

        Client = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:CloudImpact", connectionString)).CreateClient();
    }

    public async Task DisposeAsync()
    {
        await factory.DisposeAsync();
        await database.DisposeAsync();
    }
}

public class ImpactApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Route = "/api/v1/incidents";

    [Fact]
    public async Task PostCasesInOrder()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "fixtures", "post-cases.json");
        foreach (var item in JsonNode.Parse(File.ReadAllText(file))!.AsArray())
        {
            using var response = await api.Client.PostAsJsonAsync(Route, item!["request"]);
            Assert.Equal(item["expectedHttpStatus"]!.GetValue<int>(), (int)response.StatusCode);
            if (response.StatusCode != HttpStatusCode.Accepted) continue;
            Assert.Equal($"{Route}/{item["request"]!["eventId"]}", response.Headers.Location?.ToString());
            var saved = await api.Client.GetFromJsonAsync<JsonObject>(response.Headers.Location);
            Assert.Equal("Pending", saved!["status"]!.ToString());
            Assert.False(saved.ContainsKey("impacts"));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"{Route}/evt-004")).StatusCode);

        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "completed-evt-001.json")))!.AsObject();
        await using var db = NpgsqlDataSource.Create(api.ConnectionString);
        await using var complete = db.CreateCommand("""
            INSERT INTO impacts(event_id, service_id, path) VALUES
                ('evt-001','partner-api',ARRAY['partner-api','loan-api','db-core']),
                ('evt-001','payout-api',ARRAY['payout-api','db-core']),
                ('evt-001','loan-api',ARRAY['loan-api','db-core']);
            UPDATE incidents SET status='Completed', completed_at=now() WHERE event_id='evt-001';
            """);
        await complete.ExecuteNonQueryAsync();
        var actual = await api.Client.GetFromJsonAsync<JsonObject>($"{Route}/evt-001");
        foreach (var field in expected)
            Assert.True(JsonNode.DeepEquals(field.Value, actual![field.Key]), field.Key);
    }

    [Fact]
    public async Task ConcurrentPostsAndUtcReplay()
    {
        Task<HttpResponseMessage> Post(string observedAt) => api.Client.PostAsJsonAsync(Route,
            new { eventId = "race", resourceId = "db-core", topologyVersion = "v1", observedAt });
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("2026-12-19T08:00:00")).StatusCode);
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Post("2026-12-19T08:00:00Z")));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.OK, (await Post("2026-12-19T15:00:00+07:00")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post("2026-12-19T08:00:01Z")).StatusCode);

        await using var db = NpgsqlDataSource.Create(api.ConnectionString);
        await using var check = db.CreateCommand("""
            SELECT type, destination, payload, attempts, sent_at
            FROM incidents JOIN outbox USING (event_id) WHERE event_id = 'race'
            """);
        await using var rows = await check.ExecuteReaderAsync();
        Assert.True(await rows.ReadAsync());
        Assert.Equal("ResourceDown.v1", rows.GetString(0));
        Assert.Equal("resource-down", rows.GetString(1));
        var payload = JsonNode.Parse(rows.GetString(2))!;
        Assert.Equal("race", payload["eventId"]!.GetValue<string>());
        Assert.Equal("db-core", payload["resourceId"]!.GetValue<string>());
        Assert.Equal("v1", payload["topologyVersion"]!.GetValue<string>());
        Assert.Equal("2026-12-19T08:00:00.000000Z", payload["observedAt"]!.GetValue<string>());
        Assert.Equal(0, rows.GetInt32(3));
        Assert.True(rows.IsDBNull(4));
        Assert.False(await rows.ReadAsync());
    }

    [Fact]
    public async Task OutboxFailureRollsBackIncident()
    {
        await using var db = NpgsqlDataSource.Create(api.ConnectionString);
        await using var inject = db.CreateCommand(
            "ALTER TABLE outbox ADD CONSTRAINT reject_test CHECK (event_id <> 'rollback')");
        await inject.ExecuteNonQueryAsync();
        var body = new { eventId = "rollback", resourceId = "db-core", topologyVersion = "v1",
            observedAt = "2026-12-19T08:00:00Z" };
        try
        {
            using var response = await api.Client.PostAsJsonAsync(Route, body);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            await using var check = db.CreateCommand("""
                SELECT (SELECT count(*) FROM incidents WHERE event_id = 'rollback')
                     + (SELECT count(*) FROM outbox WHERE event_id = 'rollback')
                """);
            Assert.Equal(0L, await check.ExecuteScalarAsync());
        }
        finally
        {
            await using var cleanup = db.CreateCommand("ALTER TABLE outbox DROP CONSTRAINT reject_test");
            await cleanup.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync(Route, body)).StatusCode);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Failed")]
    public async Task ReplayPreservesFinalState(string status)
    {
        var body = new { eventId = status, resourceId = "partner-api", topologyVersion = "v1",
            observedAt = "2026-12-19T08:00:00Z" };
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync(Route, body)).StatusCode);
        await using var db = NpgsqlDataSource.Create(api.ConnectionString);
        await using var update = db.CreateCommand("UPDATE incidents SET status=$1 WHERE event_id=$1");
        update.Parameters.AddWithValue(status);
        await update.ExecuteNonQueryAsync();
        using var replay = await api.Client.PostAsJsonAsync(Route, body);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var saved = await api.Client.GetFromJsonAsync<JsonObject>($"{Route}/{status}");
        Assert.True(JsonNode.DeepEquals(saved, await replay.Content.ReadFromJsonAsync<JsonObject>()));
        Assert.Equal(status, saved!["status"]!.ToString());
        if (status == "Completed") Assert.Empty(saved["impacts"]!.AsArray());
        else Assert.Equal("PROCESSING_FAILED", saved["errorCode"]!.ToString());
    }

    public static IEnumerable<object[]> Cases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "impact-cases.json");
        using var data = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var item in data.RootElement.EnumerateArray())
            yield return [item.GetProperty("topologyVersion").GetString()!,
                item.GetProperty("resourceId").GetString()!, item.GetProperty("impacts").GetRawText()];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReturnsOrderedImpacts(string version, string resource, string expected)
    {
        using var response = await api.Client.GetAsync($"/api/v1/topologies/{version}/impact/{resource}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var actual = await response.Content.ReadAsStringAsync();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), actual);
    }

    [Theory]
    [InlineData("missing", "db-core")]
    [InlineData("v1", "missing")]
    public async Task UnknownRootReturns404(string version, string resource)
    {
        using var response = await api.Client.GetAsync($"/api/v1/topologies/{version}/impact/{resource}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
