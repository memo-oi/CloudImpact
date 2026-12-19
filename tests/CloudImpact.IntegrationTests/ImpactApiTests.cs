using System.Net;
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

    public async Task InitializeAsync()
    {
        await database.StartAsync();
        var connectionString = database.GetConnectionString();
        await using var db = NpgsqlDataSource.Create(connectionString);
        var seed = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "01-v1.sql"));
        // The second run checks that v1 can be imported again without duplicates.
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
