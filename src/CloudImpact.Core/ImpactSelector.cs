namespace CloudImpact.Core;

public static class ImpactSelector
{
    /// <summary>Selects one path per service for a single topology and failed resource.</summary>
    public static IReadOnlyList<Impact> Select(IEnumerable<Impact> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var best = new Dictionary<string, Impact>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (!best.TryGetValue(candidate.ServiceId, out var current) ||
                IsBetter(candidate, current))
            {
                best[candidate.ServiceId] = candidate;
            }
        }

        return best.Values.OrderBy(x => x.Hops)
            .ThenBy(x => x.ServiceId, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsBetter(Impact candidate, Impact current)
    {
        if (candidate.Hops != current.Hops)
            return candidate.Hops < current.Hops;

        for (int i = 0; i < candidate.Path.Count; i++)
        {
            int order = string.CompareOrdinal(candidate.Path[i], current.Path[i]);
            if (order != 0)
                return order < 0;
        }
        return false;
    }
}
