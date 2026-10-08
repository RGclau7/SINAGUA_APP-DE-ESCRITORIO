using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Ingresos;

/// <summary>
/// Categoría de ingresos extras (Baños comunitarios, Renta del salón…). Es un fondo: su saldo es
/// lo que ha entrado y no se ha anulado. No se borra; se deja de usar (IsActive = false).
/// </summary>
public class LocalCategoriaIngreso : SyncableEntity
{
    public const string Entity = "categorias_ingreso";

    public override string SyncEntityName => Entity;

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }
}

/// <summary>Dinero que entra a una categoría (M8). Movimiento: solo se anula con motivo.</summary>
public class LocalIngreso : VoidableMovement
{
    public const string Entity = "ingresos";

    public override string SyncEntityName => Entity;

    public Guid CategoriaId { get; set; }

    public long AmountCents { get; set; }

    /// <summary>"2026-10-07"</summary>
    public string ReceivedOn { get; set; } = "";

    public string? Note { get; set; }

    public Guid RecordedBy { get; set; }
}

/// <summary>Una categoría con lo que hay en su fondo.</summary>
public record CategoriaRow(LocalCategoriaIngreso Categoria, long SaldoCents, int Ingresos, RowState State, string? Message);

public record IngresoRow(LocalIngreso Ingreso, string Categoria, string? RecordedByName, RowState State, string? Message);

/// <summary>Lista de ingresos y la suma de los vigentes que coinciden con el filtro.</summary>
public record IngresosPage(IReadOnlyList<IngresoRow> Rows, int Page, int TotalPages, int Total, long TotalCents);

public record IngresoResult(bool Success, string? Error = null, Guid? Id = null)
{
    public static IngresoResult Fail(string error) => new(false, error);
}

/// <summary>
/// Ingresos extras en el escritorio (M8), también sin conexión: el administrador crea las
/// categorías que quiera y registra lo que entra a cada una. Un ingreso mal registrado se
/// anula con MovementVoider.
/// </summary>
public class IngresosDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    public const int PageSize = 20;

    public const long MaxAmountCents = 100_000_000;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().Date);

    /// <summary>Categorías (las que se usan primero) con su saldo.</summary>
    public async Task<IReadOnlyList<CategoriaRow>> CategoriasAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ingresos = (await db.Set<LocalIngreso>().AsNoTracking().Where(i => i.VoidedAt == null).ToListAsync(ct)).ToLookup(i => i.CategoriaId);
        var states = await StatesAsync(db, LocalCategoriaIngreso.Entity, ct);

        return (await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToListAsync(ct))
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c =>
            {
                var (state, message) = states.GetValueOrDefault(c.Id, (RowState.Synced, null));
                return new CategoriaRow(c, ingresos[c.Id].Sum(i => i.AmountCents), ingresos[c.Id].Count(), state, message);
            })
            .ToList();
    }

    public async Task<IngresoResult> CreateCategoriaAsync(UserSession session, string? name, string? description, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await ValidateCategoriaAsync(db, null, name, description, ct) is { } error)
        {
            return IngresoResult.Fail(error);
        }

        var categoria = new LocalCategoriaIngreso { Name = Registration.Clean(name), Description = NullIfEmpty(description) };
        db.Record(categoria, SyncOp.Create);
        await db.SaveChangesAsync(ct);
        return new IngresoResult(true, Id: categoria.Id);
    }

    /// <summary>Cambia el nombre, la descripción o si la categoría se sigue usando.</summary>
    public async Task<IngresoResult> UpdateCategoriaAsync(UserSession session, Guid id, string? name, string? description, bool isActive, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var categoria = await db.Set<LocalCategoriaIngreso>().FindAsync([id], ct);
        if (categoria is null)
        {
            return IngresoResult.Fail("La categoría no existe.");
        }
        if (await ValidateCategoriaAsync(db, id, name, description, ct) is { } error)
        {
            return IngresoResult.Fail(error);
        }

        var clean = Registration.Clean(name);
        var desc = NullIfEmpty(description);
        if (categoria.Name == clean && categoria.Description == desc && categoria.IsActive == isActive)
        {
            return new IngresoResult(true, Id: id);
        }

        categoria.Name = clean;
        categoria.Description = desc;
        categoria.IsActive = isActive;
        db.Record(categoria, SyncOp.Update);
        await db.SaveChangesAsync(ct);
        return new IngresoResult(true, Id: id);
    }

    /// <summary>Ingresos, el más reciente primero; null = de todas las categorías.</summary>
    public async Task<IngresosPage> ListAsync(UserSession session, Guid? categoriaId = null, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var categorias = await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var states = await StatesAsync(db, LocalIngreso.Entity, ct);

        var rows = (await db.Set<LocalIngreso>().AsNoTracking().ToListAsync(ct))
            .Where(i => categoriaId is null || i.CategoriaId == categoriaId)
            .Select(i =>
            {
                var (state, message) = states.GetValueOrDefault(i.Id, (RowState.Synced, null));
                return new IngresoRow(i, categorias.GetValueOrDefault(i.CategoriaId) ?? "(categoría sin descargar)",
                    users.GetValueOrDefault(i.RecordedBy), state, message);
            })
            .Where(r => PadronDirectory.SearchMatches(search, $"{r.Categoria} {r.Ingreso.Note} {r.RecordedByName} {DateLabel(r.Ingreso.ReceivedOn)}"))
            .OrderByDescending(r => r.Ingreso.ReceivedOn, StringComparer.Ordinal).ThenByDescending(r => r.Ingreso.CreatedAt)
            .ToList();

        var total = rows.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new IngresosPage(rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total,
            rows.Where(r => !r.Ingreso.IsVoided).Sum(r => r.Ingreso.AmountCents));
    }

    /// <summary>Registra dinero que entró a una categoría.</summary>
    public async Task<IngresoResult> RegisterAsync(UserSession session, Guid? categoriaId, string? amount, DateOnly? receivedOn, string? note, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (categoriaId is null)
        {
            return IngresoResult.Fail("Elija la categoría del ingreso.");
        }
        if (string.IsNullOrWhiteSpace(amount))
        {
            return IngresoResult.Fail("Escriba el monto.");
        }
        var cents = CuotasDirectory.ParseMoney(amount);
        if (cents is null or <= 0)
        {
            return IngresoResult.Fail("Escriba el monto en pesos, por ejemplo 250 o 250.50.");
        }
        if (cents > MaxAmountCents)
        {
            return IngresoResult.Fail("El monto es demasiado grande.");
        }
        if (receivedOn is not { } date)
        {
            return IngresoResult.Fail("Elija la fecha en que se recibió.");
        }
        if (date > Today)
        {
            return IngresoResult.Fail("La fecha no puede ser futura.");
        }
        var cleanNote = NullIfEmpty(note);
        if (cleanNote?.Length > 255)
        {
            return IngresoResult.Fail("La nota es demasiado larga (máximo 255 caracteres).");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var categoria = await db.Set<LocalCategoriaIngreso>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoriaId, ct);
        if (categoria is null)
        {
            return IngresoResult.Fail("La categoría no existe.");
        }
        if (!categoria.IsActive)
        {
            return IngresoResult.Fail($"La categoría {categoria.Name} ya no se usa; actívela para registrar ingresos.");
        }

        var ingreso = new LocalIngreso
        {
            CategoriaId = categoria.Id,
            AmountCents = cents.Value,
            ReceivedOn = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Note = cleanNote,
            RecordedBy = session.UserId,
        };
        db.Record(ingreso, SyncOp.Create);
        await db.SaveChangesAsync(ct);
        return new IngresoResult(true, Id: ingreso.Id);
    }

    /// <summary>"2026-10-07" → "07/10/2026".</summary>
    public static string DateLabel(string date)
        => DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : date;

    private static async Task<string?> ValidateCategoriaAsync(SinaguaDbContext db, Guid? exceptId, string? name, string? description, CancellationToken ct)
    {
        var clean = Registration.Clean(name);
        if (clean.Length < 2)
        {
            return "Escriba el nombre de la categoría.";
        }
        if (clean.Length > 80)
        {
            return "El nombre es demasiado largo (máximo 80 caracteres).";
        }
        if (NullIfEmpty(description)?.Length > 255)
        {
            return "La descripción es demasiado larga (máximo 255 caracteres).";
        }

        var key = PadronDirectory.SearchKey(clean);
        var taken = (await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToListAsync(ct))
            .Any(c => c.Id != exceptId && PadronDirectory.SearchKey(c.Name) == key);
        return taken ? $"Ya existe la categoría {clean}." : null;
    }

    private static string? NullIfEmpty(string? text) => Registration.Clean(text) is { Length: > 0 } t ? t : null;

    /// <summary>Estado de envío de cada registro: guardado solo aquí, rechazado o ya en el servidor.</summary>
    private static async Task<Dictionary<Guid, (RowState, string?)>> StatesAsync(SinaguaDbContext db, string entity, CancellationToken ct)
        => (await db.Outbox.AsNoTracking().Where(o => o.Entity == entity).ToListAsync(ct))
            .GroupBy(o => o.EntityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First() switch
            {
                { Status: OutboxStatus.Pending } => (RowState.Pending, "Guardado en este equipo; se enviará cuando haya internet."),
                { Status: OutboxStatus.Rejected } m => (RowState.Rejected, m.RejectionMessage),
                _ => (RowState.Synced, (string?)null),
            });

    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador registra ingresos extras.");
        }
    }
}

public class CategoriasIngresoChangeApplier : IChangeApplier
{
    public string Entity => LocalCategoriaIngreso.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, Api.ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var c = await db.Set<LocalCategoriaIngreso>().FindAsync([change.EntityId], ct);
        if (c is null)
        {
            c = new LocalCategoriaIngreso { Id = change.EntityId };
            db.Add(c);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        c.Name = Text("name") ?? c.Name;
        c.Description = Text("description");
        c.IsActive = !p.TryGetProperty("is_active", out var a) || a.ValueKind != JsonValueKind.False;
        c.ServerUpdatedAt = Text("updated_at");
        c.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalCategoriaIngreso>().ExecuteDeleteAsync(ct);
}

public class IngresosChangeApplier : IChangeApplier
{
    public string Entity => LocalIngreso.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, Api.ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var i = await db.Set<LocalIngreso>().FindAsync([change.EntityId], ct);
        if (i is null)
        {
            i = new LocalIngreso { Id = change.EntityId };
            db.Add(i);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTimeOffset? Date(string name) => DateTimeOffset.TryParse(Text(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        i.CategoriaId = Guid.TryParse(Text("categoria_id"), out var c) ? c : i.CategoriaId;
        i.AmountCents = p.TryGetProperty("amount_cents", out var amount) && amount.TryGetInt64(out var cents) ? cents : i.AmountCents;
        i.ReceivedOn = Text("received_on") ?? i.ReceivedOn;
        i.Note = Text("note");
        i.RecordedBy = Guid.TryParse(Text("recorded_by"), out var by) ? by : i.RecordedBy;
        i.VoidedAt = Date("voided_at");
        i.VoidedBy = Guid.TryParse(Text("voided_by"), out var vb) ? vb : null;
        i.VoidReason = Text("void_reason");
        i.CreatedAt = Date("created_at") ?? i.CreatedAt;
        i.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalIngreso>().ExecuteDeleteAsync(ct);
}
