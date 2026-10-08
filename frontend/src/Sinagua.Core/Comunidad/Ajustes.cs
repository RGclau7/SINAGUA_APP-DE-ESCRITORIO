using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Comunidad;

/// <summary>
/// Ajustes de cobro de la comunidad (una fila; Id = comunidad): multa fija por mes no pagado,
/// día límite, meses que se pueden pagar por adelantado, nombres de los cobradores (para el
/// recibo) y montos de la cuota (para calcular adelantos sin conexión).
/// </summary>
public class LocalAjustes : SyncableEntity
{
    public const string Entity = "ajustes";

    public override string SyncEntityName => Entity;

    [JsonIgnore]
    public string CommunityName { get; set; } = "";

    public long MultaCents { get; set; }

    public int MultaDiaLimite { get; set; } = 10;

    public int MesesAdelanto { get; set; } = 3;

    [JsonIgnore]
    public string CobradoresJson { get; set; } = "[]";

    [JsonIgnore]
    public string CuotasJson { get; set; } = "[]";

    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }

    [JsonIgnore]
    public IReadOnlyList<string> Cobradores => JsonSerializer.Deserialize<List<string>>(CobradoresJson) ?? [];

    /// <summary>(vigente desde "2026-01-01", monto) ordenados por fecha.</summary>
    [JsonIgnore]
    public IReadOnlyList<(string ValidFrom, long AmountCents)> Cuotas
        => (JsonSerializer.Deserialize<List<CuotaMonto>>(CuotasJson) ?? []).Select(c => (c.ValidFrom, c.AmountCents)).OrderBy(c => c.ValidFrom).ToList();

    public record CuotaMonto([property: JsonPropertyName("valid_from")] string ValidFrom, [property: JsonPropertyName("amount_cents")] long AmountCents);
}

public record AjustesResult(bool Success, string? Error = null)
{
    public static AjustesResult Fail(string error) => new(false, error);
}

/// <summary>Lee y cambia (el administrador) los ajustes de cobro, también sin conexión.</summary>
public class AjustesDirectory(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    public async Task<LocalAjustes> GetAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Set<LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct) ?? new LocalAjustes();
    }

    public async Task<AjustesResult> UpdateAsync(UserSession session, string multa, int diaLimite, int mesesAdelanto, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            return AjustesResult.Fail("Solo el administrador cambia los ajustes de cobro.");
        }
        var cents = string.IsNullOrWhiteSpace(multa) ? 0 : CuotasDirectory.ParseMoney(multa);
        if (cents is null or < 0)
        {
            return AjustesResult.Fail("Escriba la multa en pesos, por ejemplo 50 (o 0 si no hay multa).");
        }
        if (diaLimite is < 1 or > 28)
        {
            return AjustesResult.Fail("El día límite debe estar entre 1 y 28.");
        }
        if (mesesAdelanto is < 0 or > 24)
        {
            return AjustesResult.Fail("Se pueden pagar entre 0 y 24 meses por adelantado.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ajustes = await db.Set<LocalAjustes>().FirstOrDefaultAsync(ct);
        if (ajustes is null)
        {
            if (session.CommunityId is not { } community)
            {
                return AjustesResult.Fail("Sincronice una vez con internet antes de cambiar los ajustes.");
            }
            ajustes = new LocalAjustes { Id = community };
            db.Add(ajustes);
            await db.SaveChangesAsync(ct);
        }

        ajustes.MultaCents = cents.Value;
        ajustes.MultaDiaLimite = diaLimite;
        ajustes.MesesAdelanto = mesesAdelanto;
        db.Record(ajustes, SyncOp.Update);
        await db.SaveChangesAsync(ct);
        return new AjustesResult(true);
    }

    /// <summary>Cuota de un mes según los montos con fecha; null si aún no había cuota.</summary>
    public static long? CuotaFor(LocalAjustes ajustes, int year, int month)
    {
        var first = Months.FirstDay(year, month);
        return ajustes.Cuotas.LastOrDefault(c => string.CompareOrdinal(c.ValidFrom, first) <= 0) is { ValidFrom: not null } c ? c.AmountCents : null;
    }

    /// <summary>"Multa de $50.00 por mes no pagado antes del día 10 del mes siguiente."</summary>
    public static string Describe(LocalAjustes a)
    {
        var multa = a.MultaCents > 0
            ? $"Multa de {PadronDirectory.Money(a.MultaCents)} por cada mes no pagado antes del día {a.MultaDiaLimite} del mes siguiente."
            : "Sin multa por atraso.";
        var adelanto = a.MesesAdelanto == 0 ? "No se pagan meses por adelantado." : $"Se pueden pagar hasta {a.MesesAdelanto} meses por adelantado.";
        return $"{multa} {adelanto}";
    }
}

public class AjustesChangeApplier : IChangeApplier
{
    public string Entity => LocalAjustes.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        // Una sola fila: la de la comunidad del equipo.
        var ajustes = await db.Set<LocalAjustes>().FindAsync([change.EntityId], ct);
        if (ajustes is null)
        {
            await db.Set<LocalAjustes>().ExecuteDeleteAsync(ct);
            ajustes = new LocalAjustes { Id = change.EntityId };
            db.Add(ajustes);
        }

        long Long(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
        ajustes.CommunityName = p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : ajustes.CommunityName;
        ajustes.MultaCents = Long("multa_cents");
        ajustes.MultaDiaLimite = (int)Long("multa_dia_limite");
        ajustes.MesesAdelanto = (int)Long("meses_adelanto");
        ajustes.CobradoresJson = p.TryGetProperty("cobradores", out var c) && c.ValueKind == JsonValueKind.Array ? c.GetRawText() : "[]";
        ajustes.CuotasJson = p.TryGetProperty("cuotas", out var q) && q.ValueKind == JsonValueKind.Array ? q.GetRawText() : "[]";
        ajustes.ServerUpdatedAt = p.TryGetProperty("updated_at", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        ajustes.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalAjustes>().ExecuteDeleteAsync(ct);
}
