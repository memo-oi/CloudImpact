namespace CloudImpact.Core;

public interface IImpactQuery
{
    /// <returns>Null for an unknown root, otherwise the ordered list of affected services.</returns>
    Task<IReadOnlyList<Impact>?> FindAsync(string version, string resourceId, CancellationToken cancellationToken);
}
