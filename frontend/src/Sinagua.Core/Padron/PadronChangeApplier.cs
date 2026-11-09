using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Padron;

/// <summary>Aplica la versión del servidor de viviendas, familias y habitantes (el servidor manda).</summary>
public abstract class PadronChangeApplier<T> : IChangeApplier where T : PadronRecord, new()
{
    public abstract string Entity { get; }

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } payload)
        {
            return;
        }

        var record = await db.Set<T>().FindAsync([change.EntityId], ct);
        if (record is null)
        {
            record = new T { Id = change.EntityId };
            db.Add(record);
        }

        record.IsActive = !payload.TryGetProperty("is_active", out var active) || active.ValueKind != JsonValueKind.False;
        record.DeactivatedAt = Date(payload, "deactivated_at");
        record.DeactivationReason = Text(payload, "deactivation_reason");
        record.CreatedAt = Date(payload, "created_at") ?? record.CreatedAt;
        record.ServerUpdatedAt = Text(payload, "updated_at");
        record.UpdatedAt = change.ChangedAt;
        Fill(record, payload);
    }

    protected abstract void Fill(T record, JsonElement payload);

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<T>().ExecuteDeleteAsync(ct);

    protected static string? Text(JsonElement payload, string property)
        => payload.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    protected static Guid? Id(JsonElement payload, string property)
        => Guid.TryParse(Text(payload, property), out var id) ? id : null;

    protected static DateTimeOffset? Date(JsonElement payload, string property)
        => DateTimeOffset.TryParse(Text(payload, property), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date : null;
}

public class ViviendasChangeApplier : PadronChangeApplier<LocalVivienda>
{
    public override string Entity => LocalVivienda.Entity;

    protected override void Fill(LocalVivienda record, JsonElement payload)
    {
        record.Address = Text(payload, "address") ?? "";
        record.Neighborhood = Text(payload, "neighborhood");
        record.Reference = Text(payload, "reference");
        record.PaqueteId = Text(payload, "paquete_id");
        record.AddressKey = PadronDirectory.AddressKey(record.Address, record.Neighborhood);
    }
}

public class FamiliasChangeApplier : PadronChangeApplier<LocalFamilia>
{
    public override string Entity => LocalFamilia.Entity;

    protected override void Fill(LocalFamilia record, JsonElement payload)
    {
        record.ViviendaId = Id(payload, "vivienda_id") ?? record.ViviendaId;
        record.Name = Text(payload, "name") ?? "";
        record.HeadId = Id(payload, "head_id");
        record.CuotaEspecialCents = payload.TryGetProperty("cuota_especial_cents", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : null;
        record.Email = Text(payload, "email");
        record.PinSentAt = Date(payload, "pin_sent_at");
    }
}

public class HabitantesChangeApplier : PadronChangeApplier<LocalHabitante>
{
    public override string Entity => LocalHabitante.Entity;

    protected override void Fill(LocalHabitante record, JsonElement payload)
    {
        record.FamiliaId = Id(payload, "familia_id") ?? record.FamiliaId;
        record.Name = Text(payload, "name") ?? "";
        record.GivenNames = Text(payload, "given_names") ?? record.Name;
        record.PaternalSurname = Text(payload, "paternal_surname") ?? "";
        record.MaternalSurname = Text(payload, "maternal_surname");
        record.Phone = Text(payload, "phone");
    }
}
