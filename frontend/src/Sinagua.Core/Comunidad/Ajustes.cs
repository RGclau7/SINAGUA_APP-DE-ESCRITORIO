using System.ComponentModel.DataAnnotations.Schema;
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

    /// <summary>Ubicación y teléfono de la comunidad (los captura el superadministrador).</summary>
    [JsonIgnore]
    public string? State { get; set; }

    [JsonIgnore]
    public string? Municipality { get; set; }

    [JsonIgnore]
    public string? Locality { get; set; }

    [JsonIgnore]
    public string? Zone { get; set; }

    [JsonIgnore]
    public string? ContactPhone { get; set; }

    /// <summary>Cuota del periodo en curso (cada titular, salvo los de cuota especial).</summary>
    public long? CuotaCents { get; set; }

    /// <summary>Cada cuántos meses se cobra: 1, 2, 3, 4, 6 o 12.</summary>
    public int PeriodicidadMeses { get; set; } = 1;

    /// <summary>Días del mes en que se recibe el pago, "[1,2,…,10]".</summary>
    [JsonIgnore]
    public string DiasPagoJson { get; set; } = "[1,2,3,4,5,6,7,8,9,10]";

    [NotMapped]
    [JsonPropertyName("dias_pago")]
    public List<int> DiasPago
    {
        get => JsonSerializer.Deserialize<List<int>>(DiasPagoJson) ?? [];
        set => DiasPagoJson = JsonSerializer.Serialize(value.Distinct().Order().ToList());
    }

    /// <summary>Si se puede cobrar fuera de los días de pago.</summary>
    public bool CobroFueraDeDias { get; set; } = true;

    public long MultaCents { get; set; }

    /// <summary>Cuántos periodos se pueden pagar por adelantado.</summary>
    public int MesesAdelanto { get; set; } = 3;

    [JsonIgnore]
    public string CobradoresJson { get; set; } = "[]";

    [JsonIgnore]
    public string CuotasJson { get; set; } = "[]";

    /// <summary>Paquetes de la comunidad (vacío = los de fábrica).</summary>
    [JsonIgnore]
    public string PaquetesJson { get; set; } = "";

    [NotMapped]
    [JsonPropertyName("paquetes")]
    public List<Paquete> Paquetes
    {
        get => (string.IsNullOrEmpty(PaquetesJson) ? null : JsonSerializer.Deserialize<List<Paquete>>(PaquetesJson)) is { Count: > 0 } list ? list : Paquete.Defaults();
        set => PaquetesJson = JsonSerializer.Serialize(value);
    }

    /// <summary>Hasta cuánto gasta un cobrador sin autorización del administrador (null = sin tope).</summary>
    public long? TopeEgresoCents { get; set; }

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

/// <summary>
/// Paquete de una casa: cuántas familias caben y cuánto se paga al mes (null = la cuota general).
/// Los paquetes no se borran, porque las casas guardan su id: se desactivan.
/// </summary>
public record Paquete(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("familias")] int Familias,
    [property: JsonPropertyName("cuota_cents")] long? CuotaCents,
    [property: JsonPropertyName("activo")] bool Activo = true)
{
    public const int MaxFamilias = 10;

    /// <summary>Los tres de fábrica (1, 2 y 3 familias, con la cuota general).</summary>
    public static List<Paquete> Defaults() => [new("p1", "Paquete 1", 1, null), new("p2", "Paquete 2", 2, null), new("p3", "Paquete 3", 3, null)];

    /// <summary>El activo de menos familias: el que se propone al registrar una casa.</summary>
    public static Paquete? Default(IEnumerable<Paquete> paquetes) => paquetes.Where(p => p.Activo).OrderBy(p => p.Familias).FirstOrDefault();

    /// <summary>Todo paquete activo lleva su cuota al mes: toda casa paga la de su paquete.</summary>
    public static string? Validate(IReadOnlyCollection<Paquete> paquetes)
    {
        foreach (var p in paquetes)
        {
            if (p.Name.Trim().Length is < 2 or > 60)
            {
                return "Escriba el nombre del paquete.";
            }
            if (p.Familias is < 1 or > MaxFamilias)
            {
                return $"Las familias del paquete van de 1 a {MaxFamilias}.";
            }
            if (p.CuotaCents is <= 0)
            {
                return "La cuota del paquete debe ser mayor a cero.";
            }
            if (p.Activo && p.CuotaCents is null)
            {
                return $"Ponga la cuota al mes de «{p.Name.Trim()}».";
            }
        }
        if (paquetes.Select(p => p.Id).Distinct().Count() != paquetes.Count)
        {
            return "Paquete inválido.";
        }

        return paquetes.Any(p => p.Activo) ? null : "Debe haber al menos un paquete activo.";
    }
}

public record AjustesResult(bool Success, string? Error = null)
{
    public static AjustesResult Fail(string error) => new(false, error);
}

/// <summary>Lee y cambia (el administrador) los ajustes de cobro, también sin conexión.</summary>
public class AjustesDirectory(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    /// <summary>
    /// Todavía no se dice cómo se cobra: no hay días de pago o algún paquete activo no tiene cuota.
    /// Mientras sea así, la guía de primera vez no deja usar lo demás.
    /// </summary>
    public static bool NeedsSetup(LocalAjustes a) => a.DiasPago.Count == 0 || a.Paquetes.Any(p => p.Activo && p.CuotaCents is null);

    public async Task<LocalAjustes> GetAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Set<LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct) ?? new LocalAjustes();
    }

    /// <summary>
    /// "Cómo se cobra": cuánto paga cada titular, cada cuántos meses, qué días se recibe el pago,
    /// si se puede cobrar fuera de esos días, la multa y cuántos periodos se pueden adelantar.
    /// </summary>
    /// <param name="tope">Tope de salidas del cobrador en pesos: null no lo cambia, vacío = sin tope.</param>
    public async Task<AjustesResult> UpdateAsync(UserSession session, string cuota, int periodicidad, IReadOnlyCollection<int> dias,
        bool fueraDeDias, string multa, int adelanto, string? tope = null, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            return AjustesResult.Fail("Solo el administrador cambia cómo se cobra.");
        }
        // La cuota sale de los paquetes; aquí solo se acepta una explícita (vacía = no cambia).
        long? cuotaCents = null;
        if (!string.IsNullOrWhiteSpace(cuota) && (cuotaCents = CuotasDirectory.ParseMoney(cuota)) is null or <= 0)
        {
            return AjustesResult.Fail("Escriba la cuota en pesos, por ejemplo 150.");
        }
        if (!Calendario.Periodicidades.Contains(periodicidad))
        {
            return AjustesResult.Fail("Elija cada cuántos meses se cobra.");
        }
        if (dias.Count == 0 || dias.Any(d => d is < 1 or > 31))
        {
            return AjustesResult.Fail("Marque al menos un día en que se recibe el pago.");
        }
        var multaCents = string.IsNullOrWhiteSpace(multa) ? 0 : CuotasDirectory.ParseMoney(multa);
        if (multaCents is null or < 0)
        {
            return AjustesResult.Fail("Escriba la multa en pesos, por ejemplo 50 (o 0 si no hay multa).");
        }
        if (adelanto is < 0 or > 12)
        {
            return AjustesResult.Fail("Se pueden adelantar entre 0 y 12 periodos.");
        }
        long? topeCents = null;
        if (!string.IsNullOrWhiteSpace(tope) && (topeCents = CuotasDirectory.ParseMoney(tope)) is null or < 0)
        {
            return AjustesResult.Fail("Escriba el tope de salidas en pesos, por ejemplo 500 (o déjelo vacío si no hay tope).");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ajustes = await db.Set<LocalAjustes>().FirstOrDefaultAsync(ct);
        if (ajustes is null)
        {
            if (session.CommunityId is not { } community)
            {
                return AjustesResult.Fail("Sincronice una vez con internet antes de cambiar cómo se cobra.");
            }
            ajustes = new LocalAjustes { Id = community };
            db.Add(ajustes);
            await db.SaveChangesAsync(ct);
        }

        // El servidor recibe también los paquetes: si a uno activo le falta el precio, el cambio
        // se rechazaría. Se avisa aquí, antes de guardar, para que se complete primero.
        if (Paquete.Validate(ajustes.Paquetes) is { } paqueteError)
        {
            return AjustesResult.Fail($"Antes de guardar, complete los paquetes de casa (abajo): {paqueteError}");
        }

        ajustes.CuotaCents = cuotaCents ?? ajustes.CuotaCents;
        ajustes.PeriodicidadMeses = periodicidad;
        ajustes.DiasPago = [.. dias];
        ajustes.CobroFueraDeDias = fueraDeDias;
        ajustes.MultaCents = multaCents.Value;
        ajustes.MesesAdelanto = adelanto;
        if (tope is not null)
        {
            ajustes.TopeEgresoCents = topeCents;
        }
        db.Record(ajustes, SyncOp.Update);
        await db.SaveChangesAsync(ct);
        return new AjustesResult(true);
    }

    /// <summary>
    /// Cambia los paquetes de la comunidad (el administrador, también sin conexión). Un paquete con
    /// casas no se quita: se desactiva.
    /// </summary>
    public async Task<AjustesResult> UpdatePaquetesAsync(UserSession session, IReadOnlyList<Paquete> paquetes, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            return AjustesResult.Fail("Solo el administrador cambia los paquetes.");
        }
        var cleaned = paquetes.Select(p => p with { Name = System.Text.RegularExpressions.Regex.Replace(p.Name.Trim(), @"\s+", " ") }).ToList();
        if (Paquete.Validate(cleaned) is { } error)
        {
            return AjustesResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ajustes = await db.Set<LocalAjustes>().FirstOrDefaultAsync(ct);
        if (ajustes is null)
        {
            return AjustesResult.Fail("Sincronice una vez con internet antes de cambiar los paquetes.");
        }

        var kept = cleaned.Select(p => p.Id).ToHashSet();
        var inUse = await db.Set<LocalVivienda>().Where(v => v.IsActive && v.PaqueteId != null).Select(v => v.PaqueteId!).Distinct().ToListAsync(ct);
        if (inUse.Any(id => !kept.Contains(id)))
        {
            return AjustesResult.Fail("Hay casas con un paquete que no puede quitarse; desactívelo en lugar de borrarlo.");
        }

        ajustes.Paquetes = cleaned;
        // La cuota base del mes sale del paquete de menos familias.
        ajustes.CuotaCents = Paquete.Default(cleaned)?.CuotaCents ?? ajustes.CuotaCents;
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

    /// <summary>Resumen en palabras: "Se cobra cada mes $150.00, del 1 al 10. Multa de $50.00…".</summary>
    public static string Describe(LocalAjustes a)
    {
        var cada = a.PeriodicidadMeses switch
        {
            1 => "cada mes",
            12 => "cada año",
            var n => $"cada {n} meses",
        };
        var dias = Calendario.DescribeDias(a.DiasPago);
        var multa = a.MultaCents > 0 ? $"Si no paga a tiempo, multa de {PadronDirectory.Money(a.MultaCents)}." : "Sin multa por atraso.";
        var fuera = a.CobroFueraDeDias ? "" : " Fuera de esos días no se cobra.";
        var adelanto = a.MesesAdelanto == 0 ? "No se paga por adelantado." : a.MesesAdelanto == 1 ? "Se puede adelantar 1 periodo." : $"Se pueden adelantar hasta {a.MesesAdelanto} periodos.";
        if (a.DiasPago.Count == 0)
        {
            return $"Se cobra {cada}. Todavía no hay días de pago marcados. {multa} {adelanto}";
        }
        return $"Se cobra {cada}, {dias} de cada mes.{fuera} {multa} {adelanto}";
    }

    /// <summary>"Hoy es día de cobro" / "Hoy no es día de cobro (se cobra del 1 al 10)".</summary>
    public static (bool IsPayDay, string Text) Today(LocalAjustes a, DateTime today)
        => Calendario.EsDiaDePago(a.DiasPago, today)
            ? (true, "Hoy es día de cobro.")
            : (false, $"Hoy no es día de cobro (se cobra {Calendario.DescribeDias(a.DiasPago)} de cada mes)."
                + (a.CobroFueraDeDias ? "" : " No se pueden recibir pagos hoy."));
}

/// <summary>Cuándo se cobra (igual que App\Comunidad\Calendario en el servidor).</summary>
public static class Calendario
{
    public static readonly int[] Periodicidades = [1, 2, 3, 4, 6, 12];

    public static int Inicio(int month, int meses) => month - ((month - 1) % Math.Max(1, meses));

    public static bool EsInicio(int month, int meses) => Inicio(month, meses) == month;

    /// <summary>"octubre 2026" o "octubre–noviembre 2026".</summary>
    public static string Label(int year, int month, int meses = 1)
    {
        if (meses <= 1)
        {
            return Months.Label(year, month);
        }

        var end = new DateTime(year, month, 1).AddMonths(meses - 1);
        return $"{Months.Name(month)}–{Months.Label(end.Year, end.Month)}";
    }

    /// <summary>"Oct 2026" o "Oct–Nov 2026".</summary>
    public static string Short(int year, int month, int meses = 1)
    {
        static string Abbr(int m) => char.ToUpperInvariant(Months.Name(m)[0]) + Months.Name(m)[1..3];
        if (meses <= 1)
        {
            return $"{Abbr(month)} {year}";
        }

        var end = new DateTime(year, month, 1).AddMonths(meses - 1);
        return $"{Abbr(month)}–{Abbr(end.Month)} {end.Year}";
    }

    public static bool EsDiaDePago(IReadOnlyCollection<int> dias, DateTime date)
    {
        var days = DateTime.DaysInMonth(date.Year, date.Month);
        return dias.Count == 0 || dias.Contains(date.Day) || (date.Day == days && dias.Any(d => d > days));
    }

    /// <summary>"del 1 al 10", "los días 5 y 20" o "el día 15".</summary>
    public static string DescribeDias(IReadOnlyList<int> dias)
    {
        var d = dias.Distinct().Order().ToList();
        if (d.Count == 0)
        {
            return "cualquier día";
        }
        if (d.Count > 2 && d[^1] - d[0] == d.Count - 1)
        {
            return $"del {d[0]} al {d[^1]}";
        }
        if (d.Count == 1)
        {
            return $"el día {d[0]}";
        }

        return $"los días {string.Join(", ", d.Take(d.Count - 1))} y {d[^1]}";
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
        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        ajustes.State = Text("state");
        ajustes.Municipality = Text("municipality");
        ajustes.Locality = Text("locality");
        ajustes.Zone = Text("zone");
        ajustes.ContactPhone = Text("contact_phone");
        ajustes.MultaCents = Long("multa_cents");
        ajustes.CuotaCents = p.TryGetProperty("cuota_cents", out var cc) && cc.ValueKind == JsonValueKind.Number ? cc.GetInt64() : null;
        ajustes.PeriodicidadMeses = Math.Max(1, (int)Long("periodicidad_meses"));
        ajustes.MesesAdelanto = (int)Long("meses_adelanto");
        ajustes.CobroFueraDeDias = !p.TryGetProperty("cobro_fuera_de_dias", out var fd) || fd.ValueKind != JsonValueKind.False;
        if (p.TryGetProperty("dias_pago", out var dp) && dp.ValueKind == JsonValueKind.Array)
        {
            ajustes.DiasPagoJson = dp.GetRawText();
        }
        ajustes.CobradoresJson = p.TryGetProperty("cobradores", out var c) && c.ValueKind == JsonValueKind.Array ? c.GetRawText() : "[]";
        ajustes.PaquetesJson = p.TryGetProperty("paquetes", out var pq) && pq.ValueKind == JsonValueKind.Array ? pq.GetRawText() : "";
        ajustes.TopeEgresoCents = p.TryGetProperty("tope_egreso_cents", out var te) && te.ValueKind == JsonValueKind.Number ? te.GetInt64() : null;
        ajustes.CuotasJson = p.TryGetProperty("cuotas", out var q) && q.ValueKind == JsonValueKind.Array ? q.GetRawText() : "[]";
        ajustes.ServerUpdatedAt = p.TryGetProperty("updated_at", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        ajustes.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalAjustes>().ExecuteDeleteAsync(ct);
}
