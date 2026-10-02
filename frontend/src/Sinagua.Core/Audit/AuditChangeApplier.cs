using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Audit;

/// <summary>Guarda en el equipo los registros de la bitácora que llegan del servidor.</summary>
public class AuditChangeApplier : IChangeApplier
{
    public const string EntityName = "bitacora";

    public string Entity => EntityName;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p || !p.TryGetProperty("id", out var idElement))
        {
            return;
        }

        var id = idElement.GetInt64();
        if (await db.AuditEntries.FindAsync([id], ct) is not null)
        {
            return; // la bitácora no cambia: si ya está, es la misma
        }

        db.AuditEntries.Add(new AuditEntry
        {
            Id = id,
            CreatedAt = DateTimeOffset.Parse(Text(p, "created_at") ?? change.ChangedAt.ToString("O"), CultureInfo.InvariantCulture)
                .ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Action = Text(p, "action") ?? "",
            Label = Text(p, "label") ?? Text(p, "action") ?? "",
            Category = Text(p, "category") ?? "otros",
            Entity = Text(p, "entity"),
            EntityId = Text(p, "entity_id"),
            UserId = Guid.TryParse(Text(p, "user_id"), out var user) ? user : null,
            UserName = Text(p, "user_name"),
            DeviceId = Text(p, "device_id"),
            DataJson = p.TryGetProperty("data", out var data) && data.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? data.GetRawText() : null,
            Hash = Text(p, "hash"),
        });
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.AuditEntries.ExecuteDeleteAsync(ct);

    private static string? Text(JsonElement payload, string property)
        => payload.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
