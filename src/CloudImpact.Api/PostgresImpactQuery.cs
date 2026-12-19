using CloudImpact.Core;
using Npgsql;

internal sealed class PostgresImpactQuery(NpgsqlDataSource database) : IImpactQuery
{
    private static readonly string Sql = ReadSql();

    private static string ReadSql()
    {
        using var reader = new StreamReader(typeof(PostgresImpactQuery).Assembly
            .GetManifestResourceStream("Impact.sql")!);
        return reader.ReadToEnd();
    }

    public async Task<IReadOnlyList<Impact>?> FindAsync(
        string version, string resourceId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(Sql);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = version });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = resourceId });
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        if (!await rows.ReadAsync(cancellationToken))
            return null;

        var impacts = new List<Impact>();
        do
        {
            // The left join yields one null path for a known root without dependents.
            if (!rows.IsDBNull(0))
                impacts.Add(new Impact(rows.GetFieldValue<string[]>(0)));
        } while (await rows.ReadAsync(cancellationToken));

        return impacts;
    }
}
