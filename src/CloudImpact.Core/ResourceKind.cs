using System.Text.Json.Serialization;

namespace CloudImpact.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ResourceKind>))]
public enum ResourceKind
{
    Service,
    Database
}
