namespace CloudImpact.Core;

/// <summary>A path from an affected service to the failed resource.</summary>
public sealed class Impact
{
    public const int MaxHops = 4;

    public string ServiceId => Path[0];
    public int Hops => Path.Count - 1;
    public IReadOnlyList<string> Path { get; }

    public Impact(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count is < 2 or > MaxHops + 1)
            throw new ArgumentException($"Expected 1 to {MaxHops} hops.", nameof(path));

        var ids = path.ToArray();
        if (ids.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Resource IDs cannot be blank.", nameof(path));
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new ArgumentException("A path cannot repeat a resource.", nameof(path));

        Path = Array.AsReadOnly(ids);
    }
}
