using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sinagua.Core.Data;

namespace Sinagua.Core;

public static class JsonDefaults
{
    /// <summary>La API usa snake_case en JSON.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>
    /// Para el payload de las mutaciones: como Options, pero sin SyncEntityName (va aparte en
    /// la mutación). Se quita aquí porque [JsonIgnore] en la base no aplica a los override.
    /// </summary>
    public static readonly JsonSerializerOptions EntityPayload = new(Options)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Kind == JsonTypeInfoKind.Object && typeof(SyncableEntity).IsAssignableFrom(info.Type))
                    {
                        var entityName = info.Properties.FirstOrDefault(p => p.Name == "sync_entity_name");
                        if (entityName is not null)
                        {
                            info.Properties.Remove(entityName);
                        }
                    }
                },
            },
        },
    };
}
