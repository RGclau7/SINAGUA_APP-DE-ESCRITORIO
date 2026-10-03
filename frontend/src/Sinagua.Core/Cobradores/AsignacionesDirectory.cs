using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Cobradores;

/// <summary>Vivienda asignada a un cobrador desde StartsOn; vigente mientras EndsOn sea null (M6).</summary>
public class LocalAsignacion : SyncableEntity
{
    public const string Entity = "asignaciones";

    public override string SyncEntityName => Entity;

    public Guid CobradorId { get; set; }

    public Guid ViviendaId { get; set; }

    /// <summary>"2026-10-03"</summary>
    public string StartsOn { get; set; } = "";

    public string? EndsOn { get; set; }

    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }

    [JsonIgnore]
    public bool IsCurrent => EndsOn is null;
}

public record CobradorRow(LocalUser Cobrador, int Viviendas);

public record AsignadaRow(LocalAsignacion Asignacion, LocalVivienda Vivienda, IReadOnlyList<string> Familias, RowState State, string? Message);

/// <summary>Vivienda para elegir al asignar, con su cobrador actual si tiene.</summary>
public record ViviendaOption(LocalVivienda Vivienda, IReadOnlyList<string> Familias, Guid? CobradorId, string? CobradorName);

/// <summary>Lo que ve el cobrador de cada vivienda suya.</summary>
public record MiFamilia(string Name, string? HeadName, string? HeadPhone, long PendingCents, int PendingMonths);

public record MiViviendaRow(LocalVivienda Vivienda, IReadOnlyList<MiFamilia> Familias)
{
    public long PendingCents => Familias.Sum(f => f.PendingCents);
}

public record AsignacionResult(bool Success, string? Error = null, string? Notice = null)
{
    public static AsignacionResult Fail(string error) => new(false, error);
}

/// <summary>
/// Cobradores y asignación de viviendas en el escritorio (M6), sin esperar a la red. Al
/// reasignar, la asignación anterior se cierra aquí al momento; el servidor hace lo mismo y la
/// publica, así que no se encola.
/// </summary>
public class AsignacionesDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    public const int PageSize = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    // ---- Administrador -------------------------------------------------------------------

    public async Task<IReadOnlyList<CobradorRow>> ListCobradoresAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var counts = (await db.Set<LocalAsignacion>().AsNoTracking().Where(a => a.EndsOn == null).ToListAsync(ct))
            .GroupBy(a => a.CobradorId).ToDictionary(g => g.Key, g => g.Count());

        return (await db.Users.AsNoTracking().Where(u => u.Role == Panels.Cobrador).ToListAsync(ct))
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(u => new CobradorRow(u, counts.GetValueOrDefault(u.Id)))
            .ToList();
    }

    /// <summary>Viviendas vigentes de un cobrador.</summary>
    public async Task<IReadOnlyList<AsignadaRow>> AssignedAsync(UserSession session, Guid cobradorId, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var asignaciones = await db.Set<LocalAsignacion>().AsNoTracking().Where(a => a.CobradorId == cobradorId && a.EndsOn == null).ToListAsync(ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        var familias = (await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.IsActive).ToListAsync(ct)).ToLookup(f => f.ViviendaId);
        var ids = asignaciones.Select(a => a.Id).ToList();
        var latest = (await db.Outbox.AsNoTracking().Where(o => o.Entity == LocalAsignacion.Entity && ids.Contains(o.EntityId)).ToListAsync(ct))
            .GroupBy(o => o.EntityId).ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First());

        return asignaciones
            .Where(a => viviendas.ContainsKey(a.ViviendaId))
            .Select(a =>
            {
                var state = latest.TryGetValue(a.Id, out var m)
                    ? m.Status switch
                    {
                        OutboxStatus.Pending => (RowState.Pending, "Guardado en este equipo; se enviará cuando haya internet."),
                        OutboxStatus.Rejected => (RowState.Rejected, m.RejectionMessage),
                        _ => (RowState.Synced, (string?)null),
                    }
                    : (RowState.Synced, null);
                return new AsignadaRow(a, viviendas[a.ViviendaId], familias[a.ViviendaId].Select(f => f.Name).Order().ToList(), state.Item1, state.Item2);
            })
            .OrderBy(r => r.Vivienda.Address, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Viviendas activas para asignar, con su cobrador actual (búsqueda sin acentos).</summary>
    public async Task<IReadOnlyList<ViviendaOption>> ViviendasAsync(UserSession session, string? search = null, bool onlyWithoutCobrador = false, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var current = (await db.Set<LocalAsignacion>().AsNoTracking().Where(a => a.EndsOn == null).ToListAsync(ct))
            .GroupBy(a => a.ViviendaId).ToDictionary(g => g.Key, g => g.First().CobradorId);
        var names = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var familias = (await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.IsActive).ToListAsync(ct)).ToLookup(f => f.ViviendaId);
        var term = PadronDirectory.SearchKey(search);

        return (await db.Set<LocalVivienda>().AsNoTracking().Where(v => v.IsActive).ToListAsync(ct))
            .Where(v => !onlyWithoutCobrador || !current.ContainsKey(v.Id))
            .Where(v => term.Length == 0 || PadronDirectory.SearchKey($"{v.Label} {v.Reference} {string.Join(' ', familias[v.Id].Select(f => f.Name))}").Contains(term))
            .OrderBy(v => v.Address, StringComparer.CurrentCultureIgnoreCase)
            .Select(v =>
            {
                Guid? cobrador = current.TryGetValue(v.Id, out var c) ? c : null;
                return new ViviendaOption(v, familias[v.Id].Select(f => f.Name).Order().ToList(), cobrador,
                    cobrador is { } id && names.TryGetValue(id, out var n) ? n : null);
            })
            .ToList();
    }

    /// <summary>Asigna las viviendas al cobrador desde hoy (si tenían otro, esa asignación se cierra).</summary>
    public async Task<AsignacionResult> AssignAsync(UserSession session, Guid cobradorId, IReadOnlyCollection<Guid> viviendaIds, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (viviendaIds.Count == 0)
        {
            return AsignacionResult.Fail("Elija al menos una vivienda.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cobrador = await db.Users.FindAsync([cobradorId], ct);
        if (cobrador is null || cobrador.Role != Panels.Cobrador)
        {
            return AsignacionResult.Fail("Elija un cobrador de la comunidad.");
        }
        if (!cobrador.IsActive)
        {
            return AsignacionResult.Fail($"{cobrador.Name} está desactivado; actívelo antes de asignarle viviendas.");
        }

        var today = Today();
        int assigned = 0, moved = 0;
        foreach (var viviendaId in viviendaIds.Distinct())
        {
            if (await db.Set<LocalVivienda>().FindAsync([viviendaId], ct) is not { IsActive: true })
            {
                return AsignacionResult.Fail("Una de las viviendas está dada de baja.");
            }

            var current = await db.Set<LocalAsignacion>().FirstOrDefaultAsync(a => a.ViviendaId == viviendaId && a.EndsOn == null, ct);
            if (current?.CobradorId == cobradorId)
            {
                continue;
            }
            if (current is not null)
            {
                current.EndsOn = today;
                moved++;
            }

            db.Record(new LocalAsignacion { CobradorId = cobradorId, ViviendaId = viviendaId, StartsOn = today }, SyncOp.Create);
            assigned++;
        }

        if (assigned == 0)
        {
            return AsignacionResult.Fail($"Esas viviendas ya son de {cobrador.Name}.");
        }

        await db.SaveChangesAsync(ct);
        return new AsignacionResult(true, Notice: $"Se asignaron {assigned} vivienda(s) a {cobrador.Name}."
            + (moved > 0 ? $" {moved} tenían otro cobrador y se le quitaron." : ""));
    }

    /// <summary>Quita la vivienda al cobrador (la asignación termina hoy; no se borra).</summary>
    public async Task<AsignacionResult> EndAsync(UserSession session, Guid asignacionId, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var asignacion = await db.Set<LocalAsignacion>().FindAsync([asignacionId], ct);
        if (asignacion is null)
        {
            return AsignacionResult.Fail("Asignación no encontrada.");
        }
        if (!asignacion.IsCurrent)
        {
            return AsignacionResult.Fail("Esta asignación ya terminó.");
        }

        asignacion.EndsOn = Today();
        db.Record(asignacion, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        var label = (await db.Set<LocalVivienda>().FindAsync([asignacion.ViviendaId], ct))?.Label ?? "la vivienda";
        return new AsignacionResult(true, Notice: $"Se quitó {label} al cobrador.");
    }

    /// <summary>Pasa todas las viviendas vigentes de un cobrador a otro.</summary>
    public async Task<AsignacionResult> ReassignAllAsync(UserSession session, Guid fromId, Guid toId, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (fromId == toId)
        {
            return AsignacionResult.Fail("Elija un cobrador distinto.");
        }

        List<Guid> viviendas;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            viviendas = await db.Set<LocalAsignacion>().Where(a => a.CobradorId == fromId && a.EndsOn == null).Select(a => a.ViviendaId).ToListAsync(ct);
        }
        if (viviendas.Count == 0)
        {
            return AsignacionResult.Fail("Este cobrador no tiene viviendas asignadas.");
        }

        var result = await AssignAsync(session, toId, viviendas, ct);
        return result.Success ? result with { Notice = $"{viviendas.Count} vivienda(s) pasaron a otro cobrador." } : result;
    }

    // ---- Cobrador ------------------------------------------------------------------------

    /// <summary>
    /// Las viviendas del cobrador con sus familias, titular, teléfono y lo que deben (cargos sin
    /// anular; M7 restará lo pagado). Funciona sin conexión con lo último sincronizado.
    /// </summary>
    public async Task<PadronPage<MiViviendaRow>> MyViviendasAsync(UserSession session, string? search = null, int page = 1, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Cobrador)
        {
            throw new UnauthorizedAccessException("Esta consulta es para cobradores.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var mine = await db.Set<LocalAsignacion>().AsNoTracking().Where(a => a.CobradorId == session.UserId && a.EndsOn == null).Select(a => a.ViviendaId).ToListAsync(ct);
        var familias = (await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.IsActive && mine.Contains(f.ViviendaId)).ToListAsync(ct)).ToLookup(f => f.ViviendaId);
        var habitantes = await db.Set<LocalHabitante>().AsNoTracking().ToDictionaryAsync(h => h.Id, ct);
        var cargos = (await db.Set<LocalCargo>().AsNoTracking().Where(c => c.VoidedAt == null).ToListAsync(ct)).ToLookup(c => c.FamiliaId);
        var term = PadronDirectory.SearchKey(search);

        MiFamilia ToFamilia(LocalFamilia f)
        {
            habitantes.TryGetValue(f.HeadId ?? Guid.Empty, out var head);
            var pending = cargos[f.Id].ToList();
            return new MiFamilia(f.Name, head?.Name, head?.Phone, pending.Sum(c => c.AmountCents), pending.Count);
        }

        var rows = (await db.Set<LocalVivienda>().AsNoTracking().Where(v => mine.Contains(v.Id)).ToListAsync(ct))
            .Select(v => new MiViviendaRow(v, familias[v.Id].OrderBy(f => f.Name).Select(ToFamilia).ToList()))
            .Where(r => term.Length == 0 || PadronDirectory.SearchKey($"{r.Vivienda.Label} {r.Vivienda.Reference} {string.Join(' ', r.Familias.Select(f => $"{f.Name} {f.HeadName}"))}").Contains(term))
            .OrderBy(r => r.Vivienda.Address, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var total = rows.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PadronPage<MiViviendaRow>(rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total);
    }

    private string Today() => _time.GetLocalNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador asigna viviendas.");
        }
    }
}

/// <summary>Aplica la versión del servidor de cada asignación.</summary>
public class AsignacionesChangeApplier : IChangeApplier
{
    public string Entity => LocalAsignacion.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, Api.ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var a = await db.Set<LocalAsignacion>().FindAsync([change.EntityId], ct);
        if (a is null)
        {
            a = new LocalAsignacion { Id = change.EntityId };
            db.Add(a);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        a.CobradorId = Guid.TryParse(Text("cobrador_id"), out var c) ? c : a.CobradorId;
        a.ViviendaId = Guid.TryParse(Text("vivienda_id"), out var v) ? v : a.ViviendaId;
        a.StartsOn = Text("starts_on") ?? a.StartsOn;
        a.EndsOn = Text("ends_on");
        a.ServerUpdatedAt = Text("updated_at");
        a.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalAsignacion>().ExecuteDeleteAsync(ct);
}
