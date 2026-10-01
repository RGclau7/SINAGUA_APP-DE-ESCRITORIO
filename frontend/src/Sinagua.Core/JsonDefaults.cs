using System.Text.Json;

namespace Sinagua.Core;

public static class JsonDefaults
{
    /// <summary>La API usa snake_case en JSON.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
}
