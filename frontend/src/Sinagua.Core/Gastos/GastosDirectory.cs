using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Gastos;

/// <summary>
/// Dinero que sale de un fondo (M9): de una categoría de ingresos extras o, si FondoId es null,
/// de las cuotas del agua. Movimiento: solo se anula con motivo. El comprobante (foto o PDF) se
/// guarda en el equipo y se sube al servidor cuando hay internet.
/// </summary>
public class LocalGasto : VoidableMovement
{
    public const string Entity = "gastos";

    public override string SyncEntityName => Entity;

    public Guid? FondoId { get; set; }

    public string Concepto { get; set; } = "";

    public long AmountCents { get; set; }

    /// <summary>"2026-10-07"</summary>
    public string SpentOn { get; set; } = "";

    public string? Note { get; set; }

    public Guid RecordedBy { get; set; }

    /// <summary>Autorización del administrador (gasto del cobrador que pasó el tope).</summary>
    public Guid? AutorizacionId { get; set; }

    /// <summary>El servidor ya tiene el comprobante.</summary>
    [JsonIgnore]
    public bool HasComprobante { get; set; }

    /// <summary>Copia del comprobante en este equipo (para verlo sin internet o subirlo).</summary>
    [JsonIgnore]
    public string? ComprobantePath { get; set; }

    /// <summary>El comprobante está en el equipo y falta subirlo.</summary>
    [JsonIgnore]
    public bool ComprobantePending { get; set; }

    [JsonIgnore]
    public bool TieneComprobante => HasComprobante || ComprobantePath is not null;
}

/// <summary>Un fondo con lo que ha entrado y salido. Id null = cuotas del agua.</summary>
public record FondoRow(Guid? Id, string Name, bool IsActive, long EntradasCents, long SalidasCents)
{
    public long SaldoCents => EntradasCents - SalidasCents;
}

public record GastoRow(LocalGasto Gasto, string Fondo, string? RecordedByName, RowState State, string? Message);

public record GastosPage(IReadOnlyList<GastoRow> Rows, int Page, int TotalPages, int Total, long TotalCents);

public record GastoResult(bool Success, string? Error = null, Guid? Id = null)
{
    public static GastoResult Fail(string error) => new(false, error);
}

/// <summary>Qué gastos listar: todos, los de cuotas del agua o los de una categoría.</summary>
public record FondoFilter(bool All, Guid? FondoId)
{
    public static readonly FondoFilter Todos = new(true, null);

    public static readonly FondoFilter Cuotas = new(false, null);

    public static FondoFilter De(Guid? fondoId) => new(false, fondoId);

    public bool Matches(Guid? fondoId) => All || fondoId == FondoId;
}

/// <summary>
/// Gastos y fondos en el escritorio (M9), también sin conexión. Un gasto no puede sacar más de lo
/// que hay en su fondo; uno mal registrado se anula con MovementVoider.
/// </summary>
public class GastosDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, ComprobanteStore comprobantes, TimeProvider? time = null)
{
    public const int PageSize = 20;

    public const string CuotasFondo = "Cuotas del agua";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().Date);

    /// <summary>Cuotas del agua y cada categoría de ingresos extras, con su saldo.</summary>
    public async Task<IReadOnlyList<FondoRow>> FondosAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await FondosAsync(db, ct);
    }

    internal static async Task<IReadOnlyList<FondoRow>> FondosAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var salidas = (await db.Set<LocalGasto>().AsNoTracking().Where(g => g.VoidedAt == null).ToListAsync(ct))
            .GroupBy(g => g.FondoId ?? Guid.Empty).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountCents));
        var entradas = (await db.Set<LocalIngreso>().AsNoTracking().Where(i => i.VoidedAt == null).ToListAsync(ct))
            .GroupBy(i => i.CategoriaId).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountCents));
        var cobrado = (await db.Set<LocalPago>().AsNoTracking().Where(p => p.VoidedAt == null).ToListAsync(ct)).Sum(p => p.TotalCents);

        var categorias = (await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToListAsync(ct))
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new FondoRow(c.Id, c.Name, c.IsActive, entradas.GetValueOrDefault(c.Id), salidas.GetValueOrDefault(c.Id)));
        return [new FondoRow(null, CuotasFondo, true, cobrado, salidas.GetValueOrDefault(Guid.Empty)), .. categorias];
    }

    /// <summary>Gastos, el más reciente primero.</summary>
    public async Task<GastosPage> ListAsync(UserSession session, FondoFilter? filter = null, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        filter ??= FondoFilter.Todos;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var fondos = await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var states = await RowStates.ForAsync(db, LocalGasto.Entity, ct);

        var rows = (await db.Set<LocalGasto>().AsNoTracking().ToListAsync(ct))
            .Where(g => filter.Matches(g.FondoId))
            .Select(g =>
            {
                var (state, message) = states.GetValueOrDefault(g.Id, (RowState.Synced, null));
                var fondo = g.FondoId is { } id ? fondos.GetValueOrDefault(id) ?? "(fondo sin descargar)" : CuotasFondo;
                return new GastoRow(g, fondo, users.GetValueOrDefault(g.RecordedBy), state, message);
            })
            .Where(r => PadronDirectory.SearchMatches(search, $"{r.Gasto.Concepto} {r.Fondo} {r.Gasto.Note} {r.RecordedByName} {DateLabel(r.Gasto.SpentOn)}"))
            .OrderByDescending(r => r.Gasto.SpentOn, StringComparer.Ordinal).ThenByDescending(r => r.Gasto.CreatedAt)
            .ToList();

        var total = rows.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new GastosPage(rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total,
            rows.Where(r => !r.Gasto.IsVoided).Sum(r => r.Gasto.AmountCents));
    }

    /// <summary>Registra un gasto; el comprobante (foto o PDF) es opcional y se puede agregar después.</summary>
    /// <param name="gastoId">Id del gasto (si ya se canjeó una autorización para él).</param>
    /// <param name="autorizacionId">Autorización del administrador ya canjeada (gasto del cobrador que pasa el tope).</param>
    public async Task<GastoResult> RegisterAsync(UserSession session, Guid? fondoId, string? concepto, string? amount, DateOnly? spentOn,
        string? note, string? comprobante = null, CancellationToken ct = default, Guid? gastoId = null, Guid? autorizacionId = null)
    {
        EnsureAdmin(session);
        var cleanConcepto = Registration.Clean(concepto);
        if (cleanConcepto.Length < 3)
        {
            return GastoResult.Fail("Escriba en qué se gastó.");
        }
        if (cleanConcepto.Length > 160)
        {
            return GastoResult.Fail("El concepto es demasiado largo (máximo 160 caracteres).");
        }
        if (string.IsNullOrWhiteSpace(amount))
        {
            return GastoResult.Fail("Escriba el monto.");
        }
        var cents = CuotasDirectory.ParseMoney(amount);
        if (cents is null or <= 0)
        {
            return GastoResult.Fail("Escriba el monto en pesos, por ejemplo 250 o 250.50.");
        }
        if (spentOn is not { } date)
        {
            return GastoResult.Fail("Elija la fecha del gasto.");
        }
        if (date > Today)
        {
            return GastoResult.Fail("La fecha no puede ser futura.");
        }
        var cleanNote = Registration.Clean(note) is { Length: > 0 } n ? n : null;
        if (cleanNote?.Length > 255)
        {
            return GastoResult.Fail("La nota es demasiado larga (máximo 255 caracteres).");
        }
        if (comprobante is not null && ComprobanteStore.Validate(comprobante) is { } fileError)
        {
            return GastoResult.Fail(fileError);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var fondo = (await FondosAsync(db, ct)).FirstOrDefault(f => f.Id == fondoId);
        if (fondo is null)
        {
            return GastoResult.Fail("Elija de qué fondo sale el gasto.");
        }
        if (cents > fondo.SaldoCents)
        {
            return GastoResult.Fail($"En {fondo.Name} solo hay {PadronDirectory.Money(fondo.SaldoCents)}; no alcanza para este gasto.");
        }
        var tope = (await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.TopeEgresoCents;
        if (NeedsAuthorization(session, tope, cents.Value) && autorizacionId is null)
        {
            return GastoResult.Fail($"Este gasto pasa del tope de {PadronDirectory.Money(tope!.Value)}: necesita el código de autorización del administrador.");
        }

        var gasto = new LocalGasto
        {
            Id = gastoId ?? Guid.NewGuid(),
            AutorizacionId = autorizacionId,
            FondoId = fondoId,
            Concepto = cleanConcepto,
            AmountCents = cents.Value,
            SpentOn = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Note = cleanNote,
            RecordedBy = session.UserId,
        };
        if (comprobante is not null)
        {
            gasto.ComprobantePath = comprobantes.Save(gasto.Id, comprobante);
            gasto.ComprobantePending = true;
        }
        db.Record(gasto, SyncOp.Create);
        await db.SaveChangesAsync(ct);
        return new GastoResult(true, Id: gasto.Id);
    }

    /// <summary>Agrega o cambia el comprobante de un gasto ya registrado; se sube con la próxima sincronización.</summary>
    public async Task<GastoResult> AttachComprobanteAsync(UserSession session, Guid gastoId, string file, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (ComprobanteStore.Validate(file) is { } error)
        {
            return GastoResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var gasto = await db.Set<LocalGasto>().FindAsync([gastoId], ct);
        if (gasto is null)
        {
            return GastoResult.Fail("El gasto no existe.");
        }
        if (gasto.IsVoided)
        {
            return GastoResult.Fail("El gasto está anulado.");
        }

        gasto.ComprobantePath = comprobantes.Save(gasto.Id, file);
        gasto.ComprobantePending = true;
        await db.SaveChangesAsync(ct);
        return new GastoResult(true, Id: gastoId);
    }

    /// <summary>Ruta del comprobante para abrirlo: la copia local o, con internet, la descarga.</summary>
    public async Task<string?> ComprobanteFileAsync(ISinaguaApi api, Guid gastoId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var gasto = await db.Set<LocalGasto>().FindAsync([gastoId], ct);
        if (gasto is null)
        {
            return null;
        }
        if (gasto.ComprobantePath is { } path && File.Exists(path))
        {
            return path;
        }
        if (!gasto.HasComprobante)
        {
            return null;
        }

        var file = await api.DownloadComprobanteAsync(gastoId, ct);
        gasto.ComprobantePath = comprobantes.SaveBytes(gastoId, file.Content, file.Extension);
        await db.SaveChangesAsync(ct);
        return gasto.ComprobantePath;
    }

    /// <summary>"2026-10-07" → "07/10/2026".</summary>
    public static string DateLabel(string date) => IngresosDirectory.DateLabel(date);

    /// <summary>El administrador y el cobrador registran salidas (el cobrador, con tope).</summary>
    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel is not (Panels.Admin or Panels.Cobrador))
        {
            throw new UnauthorizedAccessException("Solo el administrador o el cobrador registran gastos.");
        }
    }

    /// <summary>Tope de salidas del cobrador sin autorización (null = sin tope).</summary>
    public async Task<long?> TopeEgresoAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.TopeEgresoCents;
    }

    /// <summary>¿Este monto necesita el código del administrador? Solo para el cobrador y sobre el tope.</summary>
    public static bool NeedsAuthorization(UserSession session, long? tope, long cents)
        => session.Panel == Panels.Cobrador && tope is { } t && cents > t;
}

/// <summary>Carpeta del equipo donde se guardan las fotos y PDF de los comprobantes.</summary>
public class ComprobanteStore(string folder)
{
    public const long MaxBytes = 10 * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".pdf"] = "application/pdf",
    };

    public string Folder => folder;

    public static string? Validate(string path)
    {
        if (!File.Exists(path))
        {
            return "No se encontró el archivo del comprobante.";
        }
        if (!Types.ContainsKey(Path.GetExtension(path).ToLowerInvariant()))
        {
            return "El comprobante debe ser una foto (JPG o PNG) o un PDF.";
        }

        return new FileInfo(path).Length > MaxBytes ? "El comprobante pesa más de 10 MB." : null;
    }

    public string Save(Guid id, string source)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant() is ".jpeg" ? ".jpg" : Path.GetExtension(source).ToLowerInvariant();
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, $"{id}.*"))
        {
            File.Delete(old);
        }
        var target = Path.Combine(folder, $"{id}{ext}");
        File.Copy(source, target, overwrite: true);
        return target;
    }

    public string SaveBytes(Guid id, byte[] content, string extension)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"{id}.{extension.TrimStart('.')}");
        File.WriteAllBytes(target, content);
        return target;
    }
}

/// <summary>
/// Después de cada sincronización sube los comprobantes que quedaron en el equipo, una vez que el
/// servidor ya aceptó su gasto. Si falla, se reintenta en la siguiente.
/// </summary>
public class ComprobanteUploader(IDbContextFactory<SinaguaDbContext> dbFactory, ISinaguaApi api) : IAfterSyncStep
{
    public async Task RunAsync(Guid deviceId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.Set<LocalGasto>().Where(g => g.ComprobantePending && g.VoidedAt == null).ToListAsync(ct);
        if (pending.Count == 0)
        {
            return;
        }

        var ids = pending.Select(g => g.Id).ToList();
        var waiting = (await db.Outbox.AsNoTracking()
                .Where(o => o.Entity == LocalGasto.Entity && ids.Contains(o.EntityId) && o.Op == SyncOp.Create && o.Status != OutboxStatus.Accepted)
                .Select(o => o.EntityId).ToListAsync(ct))
            .ToHashSet();

        foreach (var gasto in pending.Where(g => !waiting.Contains(g.Id)))
        {
            if (gasto.ComprobantePath is not { } path || !File.Exists(path))
            {
                gasto.ComprobantePending = false;
                continue;
            }

            try
            {
                await api.UploadComprobanteAsync(gasto.Id, deviceId, path, ct);
                gasto.ComprobantePending = false;
                gasto.HasComprobante = true;
            }
            catch (ApiException)
            {
                // Se reintenta en la siguiente sincronización.
            }
        }

        await db.SaveChangesAsync(ct);
    }
}

public class GastosChangeApplier : IChangeApplier
{
    public string Entity => LocalGasto.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var g = await db.Set<LocalGasto>().FindAsync([change.EntityId], ct);
        if (g is null)
        {
            g = new LocalGasto { Id = change.EntityId };
            db.Add(g);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTimeOffset? Date(string name) => DateTimeOffset.TryParse(Text(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        g.FondoId = Guid.TryParse(Text("fondo_id"), out var f) ? f : null;
        g.Concepto = Text("concepto") ?? g.Concepto;
        g.AmountCents = p.TryGetProperty("amount_cents", out var amount) && amount.TryGetInt64(out var cents) ? cents : g.AmountCents;
        g.SpentOn = Text("spent_on") ?? g.SpentOn;
        g.Note = Text("note");
        g.RecordedBy = Guid.TryParse(Text("recorded_by"), out var by) ? by : g.RecordedBy;
        g.HasComprobante = p.TryGetProperty("has_comprobante", out var hc) && hc.ValueKind == JsonValueKind.True;
        g.VoidedAt = Date("voided_at");
        g.VoidedBy = Guid.TryParse(Text("voided_by"), out var vb) ? vb : null;
        g.VoidReason = Text("void_reason");
        g.CreatedAt = Date("created_at") ?? g.CreatedAt;
        g.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalGasto>().ExecuteDeleteAsync(ct);
}
