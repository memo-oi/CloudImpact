namespace CloudImpact.Core;

/// <summary>FromId depends on ToId within the same topology version.</summary>
public sealed record Dependency(string FromId, string ToId);
