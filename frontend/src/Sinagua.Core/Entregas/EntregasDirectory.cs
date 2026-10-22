using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Entregas;

/// <summary>
/// Dinero que un cobrador entrega al encargado (M10): los recibos que incluye, lo que se esperaba
/// y lo que se contó. Movimiento: si está mal, se anula y esos recibos vuelven a quedar por entregar.
/// </summary>
public class LocalEntrega : VoidableMovement
{
    public const string Entity = "entregas";

    public override string SyncEntityName => Entity;

    /// <summary>Quien entrega (cobró esos recibos).</summary>
    public Guid CobradorId { get; set; }

    /// <summary>Quien recibe el dinero.</summary>
    public Guid ReceivedBy { get; set; }

    public long ExpectedCents { get; set; }

    public long ReceivedCents { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>Recibos incluidos, guardados en la tabla local; viajan como "pago_ids".</summary>
    [JsonIgnore]
    public string PagoIdsJson { get; set; } = "[]";

    [NotMapped]
    [JsonPropertyName("pago_ids")]
    public List<Guid> PagoIds
    {
        get => JsonSerializer.Deserialize<List<Guid>>(PagoIdsJson) ?? [];
        set => PagoIdsJson = JsonSerializer.Serialize(value);
    }

    [JsonIgnore]
    public long DifferenceCents => ReceivedCents - ExpectedCents;
}

/// <summary>Lo que una persona tiene por entregar: sus recibos vigentes que no están en una entrega.</summary>
public record CorteRow(Guid CobradorId, string Nombre, int Recibos, long TotalCents, DateTimeOffset Desde);

/// <summary>Un recibo dentro de un corte o de una entrega.</summary>
public record CorteRecibo(Guid PagoId, string Folio, string Titular, long TotalCents, DateTimeOffset PaidAt, bool IsVoided);

public record EntregaRow(LocalEntrega Entrega, string Cobrador, string Receptor, RowState State, string? Message);

public record EntregaResult(bool Success, string? Error = null, Guid? Id = null)
{
    public static EntregaResult Fail(string error) => new(false, error);
}

/// <summary>
/// Entregas y cortes en el escritorio (M10), también sin conexión. El corte de cada persona son
/// sus recibos vigentes que aún no entrega; el administrador registra lo que recibe y lo que
/// contó. El cobrador solo ve su corte y sus entregas.
/// </summary>
public class EntregasDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    public const int PageSize = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Por cada persona que cobró, lo que tiene por entregar (el que más tiene primero).</summary>
    public async Task<IReadOnlyList<CorteRow>> CortesAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureCanSee(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var names = await NamesAsync(db, ct);
        return (await PorEntregarAsync(db, ct))
            .Where(p => session.Panel == Panels.Admin || p.CobradorId == session.UserId)
            .GroupBy(p => p.CobradorId)
            .Select(g => new CorteRow(g.Key, NameOf(names, g.Key, g.First().CobradorName), g.Count(), g.Sum(p => p.TotalCents), g.Min(p => p.PaidAt)))
            .OrderByDescending(c => c.TotalCents)
            .ToList();
    }

    /// <summary>Los recibos por entregar de una persona (el detalle de su corte).</summary>
    public async Task<IReadOnlyList<CorteRecibo>> CorteAsync(UserSession session, Guid cobradorId, CancellationToken ct = default)
    {
        EnsureCanSee(session, cobradorId);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pagos = (await PorEntregarAsync(db, ct)).Where(p => p.CobradorId == cobradorId).OrderBy(p => p.PaidAt).ToList();
        return await RecibosAsync(db, pagos, ct);
    }

    /// <summary>
    /// El administrador registra que recibió el dinero de todo el corte de una persona. Si lo contado
    /// no coincide, la nota es obligatoria.
    /// </summary>
    public async Task<EntregaResult> RecibirAsync(UserSession session, Guid cobradorId, string? counted, string? note, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            return EntregaResult.Fail("Solo el administrador recibe entregas de dinero.");
        }
        if (string.IsNullOrWhiteSpace(counted))
        {
            return EntregaResult.Fail("Escriba cuánto dinero recibió.");
        }
        var cents = CuotasDirectory.ParseMoney(counted);
        if (cents is null or < 0)
        {
            return EntregaResult.Fail("Escriba el monto en pesos, por ejemplo 1500 o 1500.50.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pagos = (await PorEntregarAsync(db, ct)).Where(p => p.CobradorId == cobradorId).ToList();
        if (pagos.Count == 0)
        {
            return EntregaResult.Fail("Esta persona no tiene dinero por entregar.");
        }

        var expected = pagos.Sum(p => p.TotalCents);
        var cleanNote = Registration.Clean(note) is { Length: > 0 } n ? n : null;
        if (cents != expected && cleanNote is null)
        {
            var diff = cents.Value - expected;
            return EntregaResult.Fail($"{(diff < 0 ? "Faltan" : "Sobran")} {PadronDirectory.Money(Math.Abs(diff))}: explique la diferencia en la nota.");
        }
        if (cleanNote?.Length > 255)
        {
            return EntregaResult.Fail("La nota es demasiado larga (máximo 255 caracteres).");
        }

        var entrega = new LocalEntrega
        {
            CobradorId = cobradorId,
            ReceivedBy = session.UserId,
            ExpectedCents = expected,
            ReceivedCents = cents.Value,
            Note = cleanNote,
            ReceivedAt = _time.GetUtcNow(),
            PagoIds = pagos.Select(p => p.Id).ToList(),
        };
        db.Record(entrega, SyncOp.Create);
        await db.SaveChangesAsync(ct);
        return new EntregaResult(true, Id: entrega.Id);
    }

    /// <summary>Entregas, la más reciente primero (el cobrador solo ve las suyas).</summary>
    public async Task<PadronPage<EntregaRow>> ListAsync(UserSession session, int page = 1, CancellationToken ct = default)
    {
        EnsureCanSee(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var names = await NamesAsync(db, ct);
        var states = await RowStates.ForAsync(db, LocalEntrega.Entity, ct);
        var rows = (await db.Set<LocalEntrega>().AsNoTracking().ToListAsync(ct))
            .Where(e => session.Panel == Panels.Admin || e.CobradorId == session.UserId)
            .OrderByDescending(e => e.ReceivedAt)
            .Select(e =>
            {
                var (state, message) = states.GetValueOrDefault(e.Id, (RowState.Synced, null));
                return new EntregaRow(e, NameOf(names, e.CobradorId, null), NameOf(names, e.ReceivedBy, null), state, message);
            })
            .ToList();

        var total = rows.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PadronPage<EntregaRow>(rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total);
    }

    /// <summary>Los recibos de una entrega.</summary>
    public async Task<IReadOnlyList<CorteRecibo>> RecibosDeAsync(UserSession session, LocalEntrega entrega, CancellationToken ct = default)
    {
        EnsureCanSee(session, entrega.CobradorId);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ids = entrega.PagoIds;
        var pagos = await db.Set<LocalPago>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return await RecibosAsync(db, pagos.OrderBy(p => p.PaidAt).ToList(), ct);
    }

    /// <summary>Recibos vigentes que no están en ninguna entrega vigente.</summary>
    internal static async Task<List<LocalPago>> PorEntregarAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var entregados = (await db.Set<LocalEntrega>().AsNoTracking().Where(e => e.VoidedAt == null).ToListAsync(ct))
            .SelectMany(e => e.PagoIds).ToHashSet();
        return (await db.Set<LocalPago>().AsNoTracking().Where(p => p.VoidedAt == null).ToListAsync(ct))
            .Where(p => !entregados.Contains(p.Id))
            .ToList();
    }

    private static async Task<IReadOnlyList<CorteRecibo>> RecibosAsync(SinaguaDbContext db, IReadOnlyList<LocalPago> pagos, CancellationToken ct)
    {
        var familias = await db.Familias.AsNoTracking().ToDictionaryAsync(f => f.Id, ct);
        var habitantes = await db.Habitantes.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        return pagos.Select(p =>
        {
            var titular = familias.TryGetValue(p.FamiliaId, out var f)
                ? f.HeadId is { } head && habitantes.TryGetValue(head, out var name) ? name : f.Name
                : "(titular sin descargar)";
            return new CorteRecibo(p.Id, p.Folio, titular, p.TotalCents, p.PaidAt, p.IsVoided);
        }).ToList();
    }

    /// <summary>Nombres de las personas: usuarios del equipo y, si no están, el nombre que trae cada cobro.</summary>
    internal static async Task<Dictionary<Guid, string>> NamesAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var names = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        foreach (var p in await db.Set<LocalPago>().AsNoTracking().Where(p => p.CobradorName != null).ToListAsync(ct))
        {
            names.TryAdd(p.CobradorId, p.CobradorName!);
        }
        return names;
    }

    private static string NameOf(Dictionary<Guid, string> names, Guid id, string? fallback)
        => names.GetValueOrDefault(id) ?? fallback ?? "(persona sin descargar)";

    private static void EnsureCanSee(UserSession session, Guid? cobradorId = null)
    {
        if (session.Panel == Panels.Admin)
        {
            return;
        }
        if (session.Panel != Panels.Cobrador || (cobradorId is { } id && id != session.UserId))
        {
            throw new UnauthorizedAccessException("Cada cobrador solo ve su propio corte.");
        }
    }
}

public class EntregasChangeApplier : IChangeApplier
{
    public string Entity => LocalEntrega.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var e = await db.Set<LocalEntrega>().FindAsync([change.EntityId], ct);
        if (e is null)
        {
            e = new LocalEntrega { Id = change.EntityId };
            db.Add(e);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTimeOffset? Date(string name) => DateTimeOffset.TryParse(Text(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        long? Cents(string name) => p.TryGetProperty(name, out var v) && v.TryGetInt64(out var c) ? c : null;
        e.CobradorId = Guid.TryParse(Text("cobrador_id"), out var c) ? c : e.CobradorId;
        e.ReceivedBy = Guid.TryParse(Text("received_by"), out var r) ? r : e.ReceivedBy;
        e.ExpectedCents = Cents("expected_cents") ?? e.ExpectedCents;
        e.ReceivedCents = Cents("received_cents") ?? e.ReceivedCents;
        e.Note = Text("note");
        e.ReceivedAt = Date("received_at") ?? e.ReceivedAt;
        if (p.TryGetProperty("pago_ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
        {
            e.PagoIds = ids.EnumerateArray().Select(x => Guid.TryParse(x.GetString(), out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        }
        e.VoidedAt = Date("voided_at");
        e.VoidedBy = Guid.TryParse(Text("voided_by"), out var vb) ? vb : null;
        e.VoidReason = Text("void_reason");
        e.CreatedAt = Date("created_at") ?? e.CreatedAt;
        e.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalEntrega>().ExecuteDeleteAsync(ct);
}
