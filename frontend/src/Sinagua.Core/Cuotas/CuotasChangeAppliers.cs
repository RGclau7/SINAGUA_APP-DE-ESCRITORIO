using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Cuotas;

/// <summary>Aplica la versión del servidor de cuotas, periodos y cargos (el servidor manda).</summary>
public class CuotasChangeApplier : IChangeApplier
{
    public string Entity => LocalCuota.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var cuota = await db.Set<LocalCuota>().FindAsync([change.EntityId], ct) ?? Add(db, new LocalCuota { Id = change.EntityId });
        cuota.AmountCents = Json.Long(p, "amount_cents");
        cuota.ValidFrom = (Json.Text(p, "valid_from") ?? "")[..Math.Min(10, (Json.Text(p, "valid_from") ?? "").Length)];
        cuota.Note = Json.Text(p, "note");
        cuota.ServerUpdatedAt = Json.Text(p, "updated_at");
        cuota.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalCuota>().ExecuteDeleteAsync(ct);

    internal static T Add<T>(SinaguaDbContext db, T entity) where T : class
    {
        db.Add(entity);
        return entity;
    }
}

public class PeriodosChangeApplier : IChangeApplier
{
    public string Entity => LocalPeriodo.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var periodo = await db.Set<LocalPeriodo>().FindAsync([change.EntityId], ct) ?? CuotasChangeApplier.Add(db, new LocalPeriodo { Id = change.EntityId });
        periodo.Year = (int)Json.Long(p, "year");
        periodo.Month = (int)Json.Long(p, "month");
        periodo.CuotaId = Guid.TryParse(Json.Text(p, "cuota_id"), out var cuota) ? cuota : periodo.CuotaId;
        periodo.AmountCents = Json.Long(p, "amount_cents");
        periodo.Meses = (int)Math.Max(1, Json.Long(p, "meses"));
        periodo.ServerUpdatedAt = Json.Text(p, "updated_at");
        periodo.UpdatedAt = change.ChangedAt;

        // Quita los cargos que este equipo calculó sin conexión y el servidor no hizo
        // (por ejemplo, una familia que otro equipo ya había dado de baja).
        if (p.TryGetProperty("cargo_ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
        {
            var server = ids.EnumerateArray().Select(i => Guid.TryParse(i.GetString(), out var g) ? g : Guid.Empty).ToHashSet();
            var local = await db.Set<LocalCargo>().Where(c => c.PeriodoId == periodo.Id).ToListAsync(ct);
            db.RemoveRange(local.Where(c => !server.Contains(c.Id)));
        }
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalPeriodo>().ExecuteDeleteAsync(ct);
}

public class CargosChangeApplier : IChangeApplier
{
    public string Entity => LocalCargo.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var cargo = await db.Set<LocalCargo>().FindAsync([change.EntityId], ct) ?? CuotasChangeApplier.Add(db, new LocalCargo { Id = change.EntityId });
        cargo.PeriodoId = Guid.TryParse(Json.Text(p, "periodo_id"), out var periodo) ? periodo : null;
        cargo.Concept = Json.Text(p, "concept") ?? LocalCargo.Cuota;
        cargo.Description = Json.Text(p, "description");
        cargo.FamiliaId = Guid.TryParse(Json.Text(p, "familia_id"), out var familia) ? familia : cargo.FamiliaId;
        cargo.Year = (int)Json.Long(p, "year");
        cargo.Month = (int)Json.Long(p, "month");
        cargo.AmountCents = Json.Long(p, "amount_cents");
        cargo.Meses = (int)Math.Max(1, Json.Long(p, "meses"));
        cargo.VoidedAt = DateTimeOffset.TryParse(Json.Text(p, "voided_at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) ? at : null;
        cargo.VoidedBy = Guid.TryParse(Json.Text(p, "voided_by"), out var by) ? by : null;
        cargo.VoidReason = Json.Text(p, "void_reason");
        cargo.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalCargo>().ExecuteDeleteAsync(ct);
}

internal static class Json
{
    public static string? Text(JsonElement p, string name)
        => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static long Long(JsonElement p, string name)
        => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
}
