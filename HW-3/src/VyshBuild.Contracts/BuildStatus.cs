using System.Text.Json.Serialization;

namespace VyshBuild.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuildStatus
{
    Succeeded,
    Failed
}
