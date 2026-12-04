using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Data;
using Sinagua.Core.Users;

namespace Sinagua.Core.Padron;

public enum PadronStatus
{
    Active,
    Inactive,
    All,
}

/// <summary>Estado de sincronización de una fila (igual que en usuarios).</summary>
public enum RowState
{
    Synced,
    Pending,
    Rejected,
}

public record ViviendaRow(LocalVivienda Vivienda, IReadOnlyList<string> Familias, RowState State, string? Message);

public record FamiliaRow(LocalFamilia Familia, string ViviendaLabel, string? HeadName, int Members, RowState State, string? Message, string? PaqueteLabel = null,
    EstadoPago? Pago = null);

/// <summary>Cómo va una familia con sus pagos.</summary>
public enum EstadoPagoKind
{
    /// <summary>No debe nada.</summary>
    AlDia,

    /// <summary>Solo debe el periodo en curso (todavía a tiempo).</summary>
    PorPagar,

    /// <summary>Debe periodos pasados o multas.</summary>
    Atrasada,
}

/// <summary>
/// Lo que debe una familia: cuánto, cuántos cargos de periodos pasados (o multas) y cuántos del periodo
/// en curso. Un periodo se paga en su mes; desde el mes siguiente ya está atrasado.
/// </summary>
public record EstadoPago(long DebeCents, int Atrasados, int DelPeriodo)
{
    public static readonly EstadoPago AlDia = new(0, 0, 0);

    public EstadoPagoKind Kind => Atrasados > 0 ? EstadoPagoKind.Atrasada : DelPeriodo > 0 ? EstadoPagoKind.PorPagar : EstadoPagoKind.AlDia;

    /// <summary>"Al día", "Por pagar $150.00" o "Debe 2 · $350.00".</summary>
    public string Label => Kind switch
    {
        EstadoPagoKind.Atrasada => $"Debe {PadronDirectory.Money(DebeCents)}",
        EstadoPagoKind.PorPagar => $"Por pagar {PadronDirectory.Money(DebeCents)}",
        _ => "Al día",
    };

    public string Tip => Kind switch
    {
        EstadoPagoKind.Atrasada => Atrasados == 1 ? "Tiene 1 pago atrasado (cuota o multa)." : $"Tiene {Atrasados} pagos atrasados (cuotas o multas).",
        EstadoPagoKind.PorPagar => "Le falta pagar el periodo en curso; todavía está a tiempo.",
        _ => "No debe nada.",
    };
}

public record HabitanteRow(LocalHabitante Habitante, string FamiliaName, string ViviendaLabel, bool IsHead, RowState State, string? Message);

public record PadronPage<T>(IReadOnlyList<T> Rows, int Page, int TotalPages, int Total);

/// <summary>Un paquete para elegir en un formulario: cuántas familias caben y su cuota.</summary>
public record PaqueteOption(string? Id, string Label, int Familias = 1, long? CuotaCents = null)
{
    public static PaqueteOption From(Paquete p)
        => new(p.Id, $"{p.Name} · hasta {p.Familias} {(p.Familias == 1 ? "familia" : "familias")} · {(p.CuotaCents is { } c ? $"{PadronDirectory.Money(c)} al mes" : "sin cuota todavía")}",
            p.Familias, p.CuotaCents);
}

/// <summary>Una casa registrada: su paquete y los titulares que ya viven ahí.</summary>
public record CasaInfo(Guid Id, string Label, string? PaqueteId, IReadOnlyList<string> Titulares);

/// <summary>Opción para listas desplegables (viviendas, familias, integrantes).</summary>
public record PadronOption(Guid Id, string Label)
{
    /// <summary>Lo que se escribe y se busca en las listas con búsqueda.</summary>
    public override string ToString() => Label;
}

/// <summary>
/// Datos de una persona del padrón; el teléfono es opcional. Al registrar a un titular,
/// <see cref="Email"/> es el correo de su familia (ahí le llega su PIN para la app móvil).
/// </summary>
public record HabitanteForm(string GivenNames, string PaternalSurname, string? MaternalSurname, string? Phone, string? Email = null)
{
    public string FullName => Registration.FullName(GivenNames, PaternalSurname, MaternalSurname);
}

/// <summary>
/// CDU3: alta de una familia con su titular. Si <see cref="ViviendaId"/> es null se usa el domicilio
/// escrito (y si ya existe, la misma vivienda). <see cref="OtrosTitulares"/> registra una familia más
/// por cada titular, en la misma casa, hasta las familias que permite el paquete.
/// </summary>
public record FamilyRegistration(Guid? ViviendaId, string Address, string? Neighborhood, string? Reference,
    string? FamilyName, HabitanteForm Titular, bool ConfirmSharedAddress = false, string? CuotaEspecial = null, string? PaqueteId = null,
    IReadOnlyList<HabitanteForm>? OtrosTitulares = null);

public enum ConfirmationKind
{
    /// <summary>El domicilio ya tiene familias (CDU3, 4a).</summary>
    SharedAddress,

    /// <summary>La familia o vivienda tiene adeudo (CDU5, 3b).</summary>
    Debt,
}

public record PadronResult(bool Success, string? Error = null, Guid? Id = null, string? Notice = null,
    ConfirmationKind? Confirmation = null, string? ConfirmationMessage = null)
{
    public static PadronResult Fail(string error) => new(false, error);

    public static PadronResult Confirm(ConfirmationKind kind, string message) => new(false, Confirmation: kind, ConfirmationMessage: message);

    public bool NeedsConfirmation => Confirmation is not null;
}

/// <summary>
/// Padrón en el escritorio (CDU3 a CDU5): viviendas, familias y habitantes, sin esperar a la red.
/// Valida igual que el servidor, guarda en SQLite y encola la mutación. Las bajas en cascada
/// (vivienda → familias → integrantes) se reflejan aquí al momento; el servidor las repite y
/// publica, así que no se encolan.
/// </summary>
public class PadronDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, IDebtLookup debts)
{
    public const int PageSize = 20;
    public const int MaxReasonLength = 190;

    /// <summary>Motivos de las bajas en cascada (los mismos que usa el servidor).</summary>
    public const string CascadeVivienda = "Baja de la vivienda";
    public const string CascadeFamilia = "Baja de la familia";

    // ---- Consultas -----------------------------------------------------------------------

    public async Task<PadronPage<FamiliaRow>> ListFamiliasAsync(UserSession session, string? search = null, PadronStatus status = PadronStatus.Active, int page = 1,
        CancellationToken ct = default, DateTime? today = null)
    {
        EnsureCanRegister(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var estados = await EstadosDePagoAsync(db, today ?? DateTime.Today, ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        var habitantes = await db.Set<LocalHabitante>().AsNoTracking().ToListAsync(ct);
        var byFamilia = habitantes.ToLookup(h => h.FamiliaId);
        var names = habitantes.ToDictionary(h => h.Id, h => h.Name);
        var familias = await db.Set<LocalFamilia>().AsNoTracking().ToListAsync(ct);
        var paquetes = (await PaquetesAsync(db, ct)).ToDictionary(p => p.Id);
        string? PaqueteOf(Guid viviendaId) => viviendas.TryGetValue(viviendaId, out var v) && v.PaqueteId is { } id && paquetes.TryGetValue(id, out var p)
            ? p.CuotaCents is { } c ? $"{p.Name} · {Money(c)} al mes" : p.Name
            : null;

        var filtered = familias
            .Where(f => Matches(status, f))
            .Where(f => SearchMatches(search,
                $"{f.Name} {(viviendas.TryGetValue(f.ViviendaId, out var v) ? $"{v.Label} {v.Reference}" : "")} {(f.HeadId is { } h && names.TryGetValue(h, out var hn) ? hn : "")}"))
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return await PageAsync(db, LocalFamilia.Entity, filtered, page, f => f.Id, (f, state, message) => new FamiliaRow(
            f,
            viviendas.TryGetValue(f.ViviendaId, out var v) ? v.Label : "",
            f.HeadId is { } head && names.TryGetValue(head, out var headName) ? headName : null,
            byFamilia[f.Id].Count(h => h.IsActive),
            state, message, PaqueteOf(f.ViviendaId), estados.GetValueOrDefault(f.Id, EstadoPago.AlDia)), ct);
    }

    /// <summary>Estado de pago de cada familia: cargos sin anular y sin pago, atrasados o del periodo en curso.</summary>
    public static async Task<Dictionary<Guid, EstadoPago>> EstadosDePagoAsync(SinaguaDbContext db, DateTime today, CancellationToken ct = default)
    {
        var paid = await Cobranza.CobranzaDirectory.PaidFoliosAsync(db, ct);
        var current = today.Year * 12 + today.Month;
        return (await db.Cargos.AsNoTracking().Where(c => c.VoidedAt == null).ToListAsync(ct))
            .Where(c => !paid.ContainsKey(c.Id))
            .GroupBy(c => c.FamiliaId)
            .ToDictionary(g => g.Key, g =>
            {
                var atrasados = g.Count(c => c.IsMulta || c.Year * 12 + c.Month < current);
                var delPeriodo = g.Count(c => !c.IsMulta && c.Year * 12 + c.Month == current);
                return new EstadoPago(g.Sum(c => c.AmountCents), atrasados, delPeriodo);
            });
    }

    public async Task<PadronPage<HabitanteRow>> ListHabitantesAsync(UserSession session, string? search = null, PadronStatus status = PadronStatus.Active, int page = 1, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        var familias = await db.Set<LocalFamilia>().AsNoTracking().ToDictionaryAsync(f => f.Id, ct);
        var habitantes = await db.Set<LocalHabitante>().AsNoTracking().ToListAsync(ct);

        var digits = Registration.NormalizePhone(search ?? "");
        var filtered = habitantes
            .Where(h => Matches(status, h))
            .Where(h => SearchMatches(search, $"{h.Name} {(familias.TryGetValue(h.FamiliaId, out var f) ? f.Name : "")}")
                || (digits.Length >= 3 && h.Phone?.Contains(digits) == true))
            .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return await PageAsync(db, LocalHabitante.Entity, filtered, page, h => h.Id, (h, state, message) =>
        {
            familias.TryGetValue(h.FamiliaId, out var f);
            var label = f is not null && viviendas.TryGetValue(f.ViviendaId, out var v) ? v.Label : "";
            return new HabitanteRow(h, f?.Name ?? "", label, f?.HeadId == h.Id, state, message);
        }, ct);
    }

    public async Task<PadronPage<ViviendaRow>> ListViviendasAsync(UserSession session, string? search = null, PadronStatus status = PadronStatus.Active, int page = 1, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familias = (await db.Set<LocalFamilia>().AsNoTracking().ToListAsync(ct)).ToLookup(f => f.ViviendaId);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToListAsync(ct);

        var filtered = viviendas
            .Where(v => Matches(status, v))
            .Where(v => SearchMatches(search, $"{v.Label} {v.Reference} {string.Join(' ', familias[v.Id].Select(f => f.Name))}"))
            .OrderBy(v => v.Address, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return await PageAsync(db, LocalVivienda.Entity, filtered, page, v => v.Id, (v, state, message) => new ViviendaRow(
            v,
            familias[v.Id].Where(f => f.IsActive).Select(f => f.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
            state, message), ct);
    }

    /// <summary>Paquetes activos de la comunidad (más el que ya tiene una casa, aunque esté desactivado), el de menos familias primero.</summary>
    public async Task<IReadOnlyList<PaqueteOption>> ActivePaquetesAsync(string? includeId = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await PaquetesAsync(db, ct)).Where(p => p.Activo || p.Id == includeId).OrderBy(p => p.Familias).Select(PaqueteOption.From).ToList();
    }

    public async Task<IReadOnlyList<PadronOption>> ActiveViviendasAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Set<LocalVivienda>().AsNoTracking().Where(v => v.IsActive).ToListAsync(ct))
            .OrderBy(v => v.Address, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new PadronOption(v.Id, v.Label))
            .ToList();
    }

    public async Task<IReadOnlyList<PadronOption>> ActiveFamiliasAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        return (await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.IsActive).ToListAsync(ct))
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new PadronOption(f.Id, viviendas.TryGetValue(f.ViviendaId, out var v) ? $"{f.Name} · {v.Label}" : f.Name))
            .ToList();
    }

    /// <summary>Las familias activas de una casa: "Ramírez Méndez · titular Martín Ramírez Méndez".</summary>
    public async Task<IReadOnlyList<string>> CasaFamiliasAsync(Guid viviendaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familias = await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.ViviendaId == viviendaId && f.IsActive).ToListAsync(ct);
        var heads = familias.Select(f => f.HeadId).OfType<Guid>().ToList();
        var names = await db.Set<LocalHabitante>().AsNoTracking().Where(h => heads.Contains(h.Id)).ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        return familias.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(f => f.HeadId is { } h && names.TryGetValue(h, out var n) ? $"{f.Name} · titular {n}" : f.Name)
            .ToList();
    }

    /// <summary>Datos del titular (para corregirlos desde la ficha de la familia).</summary>
    public async Task<LocalHabitante?> HabitanteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Set<LocalHabitante>().AsNoTracking().FirstOrDefaultAsync(h => h.Id == id, ct);
    }

    /// <summary>Integrantes activos de una familia (para elegir titular).</summary>
    public async Task<IReadOnlyList<PadronOption>> MembersAsync(Guid familiaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Set<LocalHabitante>().AsNoTracking().Where(h => h.FamiliaId == familiaId && h.IsActive).ToListAsync(ct))
            .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(h => new PadronOption(h.Id, h.Name))
            .ToList();
    }

    /// <summary>Paquete y titulares de una casa activa (null si no existe o está de baja).</summary>
    public async Task<CasaInfo?> CasaInfoAsync(Guid viviendaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Set<LocalVivienda>().AsNoTracking().FirstOrDefaultAsync(v => v.Id == viviendaId && v.IsActive, ct) is not { } v)
        {
            return null;
        }
        var titulares = (await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.ViviendaId == viviendaId && f.IsActive).Select(f => f.Name).ToListAsync(ct))
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new CasaInfo(v.Id, v.Label, v.PaqueteId, titulares);
    }

    /// <summary>
    /// Para avisar mientras se escribe: si el domicilio ya existe y tiene familias activas, el aviso
    /// "En … ya vive: …". Null si es un domicilio nuevo o sin familias.
    /// </summary>
    public async Task<string?> SharedAddressWarningAsync(Guid? viviendaId, string address, string? neighborhood, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var vivienda = await FindViviendaAsync(db, viviendaId, address, neighborhood, ct);
        return vivienda is null ? null : await SharedAddressMessageAsync(db, vivienda, ct);
    }

    // ---- Alta completa (CDU3) ------------------------------------------------------------

    public async Task<PadronResult> RegisterFamilyAsync(UserSession session, FamilyRegistration form, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        var titular = NormalizeHabitante(form.Titular);
        var familyName = Clean(form.FamilyName) ?? Clean($"{titular.PaternalSurname} {titular.MaternalSurname}");
        var otros = (form.OtrosTitulares ?? []).Select(NormalizeHabitante).ToList();

        var especialError = ValidateCuotaEspecial(form.CuotaEspecial, out var especial)
            ?? (especial is not null && !CanManage(session) ? CuotaEspecialSoloAdmin : null);
        var error = ValidateHabitante(titular) ?? ValidateFamilyName(familyName) ?? especialError ?? ValidateEmail(titular.Email);
        for (var i = 0; error is null && i < otros.Count; i++)
        {
            error = (ValidateHabitante(otros[i]) ?? ValidateEmail(otros[i].Email)) is { } e ? $"Titular {i + 2}: {e}" : null;
        }
        if (error is not null)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var address = Clean(form.Address) ?? "";
        var neighborhood = Clean(form.Neighborhood);
        var vivienda = await FindViviendaAsync(db, form.ViviendaId, address, neighborhood, ct);
        if (form.ViviendaId is not null && vivienda is null)
        {
            return PadronResult.Fail("Elija una vivienda activa.");
        }

        var paquetes = await PaquetesAsync(db, ct);
        var elegido = form.PaqueteId is null ? null : paquetes.FirstOrDefault(p => p.Id == form.PaqueteId);
        if (form.PaqueteId is not null && elegido is not { Activo: true } && form.PaqueteId != vivienda?.PaqueteId)
        {
            return PadronResult.Fail("Elija un paquete de la lista.");
        }

        if (vivienda is null && ValidateVivienda(address) is { } addressError)
        {
            return PadronResult.Fail(addressError);
        }

        // Primero si caben (así no se pide confirmar algo que no se puede guardar).
        var paquete = elegido ?? paquetes.FirstOrDefault(p => p.Id == (vivienda?.PaqueteId ?? Paquete.Default(paquetes)?.Id));
        var viven = vivienda is null ? 0 : await db.Set<LocalFamilia>().CountAsync(f => f.ViviendaId == vivienda.Id && f.IsActive, ct);
        if (paquete is not null && viven + 1 + otros.Count > paquete.Familias)
        {
            var quedan = Math.Max(0, paquete.Familias - viven);
            return PadronResult.Fail(otros.Count > 0 && quedan > 0
                ? $"El {paquete.Name} permite hasta {paquete.Familias} familia(s) y en esta casa solo queda lugar para {quedan}. Elija un paquete con más familias."
                : $"{vivienda?.Label} tiene el {paquete.Name}, que permite hasta {paquete.Familias} familia(s). Elija un paquete con más familias para registrar otra.");
        }

        if (vivienda is not null && !form.ConfirmSharedAddress && await SharedAddressMessageAsync(db, vivienda, ct) is { } message)
        {
            return PadronResult.Confirm(ConfirmationKind.SharedAddress, message);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (vivienda is null)
        {
            vivienda = NewVivienda(address, neighborhood, Clean(form.Reference));
            vivienda.PaqueteId = form.PaqueteId ?? Paquete.Default(paquetes)?.Id;
            db.Record(vivienda, SyncOp.Create);
        }
        else if (form.PaqueteId is not null && form.PaqueteId != vivienda.PaqueteId)
        {
            vivienda.PaqueteId = form.PaqueteId;
            db.Record(vivienda, SyncOp.Update);
        }

        var familia = await AddTitularAsync(db, vivienda, titular, familyName!, especial, ct);
        foreach (var otro in otros)
        {
            await AddTitularAsync(db, vivienda, otro, Clean($"{otro.PaternalSurname} {otro.MaternalSurname}")!, null, ct);
        }
        await tx.CommitAsync(ct);

        return new PadronResult(true, Id: familia.Id);
    }

    /// <summary>Una familia con su titular; el titular se fija cuando ya es integrante, igual que en el servidor.</summary>
    private static async Task<LocalFamilia> AddTitularAsync(SinaguaDbContext db, LocalVivienda vivienda, HabitanteForm titular, string familyName, long? especial, CancellationToken ct)
    {
        var familia = new LocalFamilia { ViviendaId = vivienda.Id, Name = familyName, CuotaEspecialCents = especial, Email = NormalizeEmail(titular.Email) };
        db.Record(familia, SyncOp.Create);
        var person = NewHabitante(familia.Id, titular);
        db.Record(person, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        familia.HeadId = person.Id;
        db.Record(familia, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return familia;
    }

    // ---- Viviendas -----------------------------------------------------------------------

    public async Task<PadronResult> CreateViviendaAsync(UserSession session, string address, string? neighborhood, string? reference, string? paqueteId = null, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        address = Clean(address) ?? "";
        if (ValidateVivienda(address) is { } error)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var paquetes = await PaquetesAsync(db, ct);
        if (paqueteId is not null && paquetes.FirstOrDefault(p => p.Id == paqueteId) is not { Activo: true })
        {
            return PadronResult.Fail("Elija un paquete de la lista.");
        }
        var vivienda = NewVivienda(address, Clean(neighborhood), Clean(reference));
        vivienda.PaqueteId = paqueteId ?? Paquete.Default(paquetes)?.Id;
        db.Record(vivienda, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: vivienda.Id);
    }

    /// <param name="paqueteId">null deja el que tenga.</param>
    public async Task<PadronResult> UpdateViviendaAsync(UserSession session, Guid id, string address, string? neighborhood, string? reference, string? paqueteId = null, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        address = Clean(address) ?? "";
        if (ValidateVivienda(address) is { } error)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var vivienda = await db.Set<LocalVivienda>().FindAsync([id], ct);
        if (vivienda is null)
        {
            return PadronResult.Fail("Vivienda no encontrada.");
        }

        if (paqueteId is not null && paqueteId != vivienda.PaqueteId)
        {
            var paquetes = await PaquetesAsync(db, ct);
            if (paquetes.FirstOrDefault(p => p.Id == paqueteId) is not { Activo: true } nuevo)
            {
                return PadronResult.Fail("Elija un paquete de la lista.");
            }
            var viven = await db.Set<LocalFamilia>().CountAsync(f => f.ViviendaId == id && f.IsActive, ct);
            if (viven > nuevo.Familias)
            {
                return PadronResult.Fail($"En {vivienda.Label} viven {viven} familias y ese paquete solo permite {nuevo.Familias}. Elija un paquete con más familias.");
            }
            vivienda.PaqueteId = paqueteId;
        }

        vivienda.Address = address;
        vivienda.Neighborhood = Clean(neighborhood);
        vivienda.Reference = Clean(reference);
        vivienda.AddressKey = AddressKey(vivienda.Address, vivienda.Neighborhood);
        db.Record(vivienda, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: id);
    }

    // ---- Familias ------------------------------------------------------------------------

    /// <param name="cuotaEspecial">null deja la que tenga; "" la quita; "300" la fija.</param>
    /// <param name="email">null deja el que tenga; si cambia, el servidor envía un PIN nuevo al correo nuevo.</param>
    public async Task<PadronResult> UpdateFamiliaAsync(UserSession session, Guid id, string name, Guid viviendaId, Guid? headId, string? cuotaEspecial = null, string? email = null, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        var clean = Clean(name);
        var especialError = ValidateCuotaEspecial(cuotaEspecial, out var especial);
        var emailError = email is null ? null : NormalizeEmail(email) is null ? "Escriba el correo de la familia: ahí le llega su PIN para la app." : ValidateEmail(email);
        if ((ValidateFamilyName(clean) ?? especialError ?? emailError) is { } error)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familia = await db.Set<LocalFamilia>().FindAsync([id], ct);
        if (familia is null)
        {
            return PadronResult.Fail("Familia no encontrada.");
        }
        if (viviendaId != familia.ViviendaId)
        {
            if (await db.Set<LocalVivienda>().FindAsync([viviendaId], ct) is not { IsActive: true } destino)
            {
                return PadronResult.Fail("No se puede mover la familia a una vivienda dada de baja.");
            }
            if (await FitsErrorAsync(db, destino, await PaquetesAsync(db, ct), ct) is { } full)
            {
                return PadronResult.Fail(full);
            }
        }
        if (headId is { } head && headId != familia.HeadId)
        {
            var member = await db.Set<LocalHabitante>().FindAsync([head], ct);
            if (member is null || !member.IsActive || member.FamiliaId != id)
            {
                return PadronResult.Fail("El titular debe ser un integrante activo de la familia.");
            }
        }

        familia.Name = clean!;
        familia.ViviendaId = viviendaId;
        familia.HeadId = headId;
        if (cuotaEspecial is not null && especial != familia.CuotaEspecialCents)
        {
            if (!CanManage(session))
            {
                return PadronResult.Fail(CuotaEspecialSoloAdmin);
            }
            familia.CuotaEspecialCents = especial;
        }
        if (email is not null)
        {
            familia.Email = NormalizeEmail(email);
        }
        db.Record(familia, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: id);
    }

    /// <summary>
    /// Pide al servidor que envíe de nuevo el PIN de la familia (uno nuevo; el anterior deja de
    /// servir). Funciona sin internet: sale cuando el equipo sincroniza.
    /// </summary>
    public async Task<PadronResult> ResendPinAsync(UserSession session, Guid id, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familia = await db.Set<LocalFamilia>().FindAsync([id], ct);
        if (familia is null)
        {
            return PadronResult.Fail("Familia no encontrada.");
        }
        if (!familia.IsActive)
        {
            return PadronResult.Fail("La familia está dada de baja; reactívela antes de enviarle su PIN.");
        }
        if (string.IsNullOrWhiteSpace(familia.Email))
        {
            return PadronResult.Fail("La familia no tiene correo. Escríbalo y guarde para enviarle su PIN.");
        }

        familia.ResendPin = true;
        familia.PinSentAt = null;
        db.Record(familia, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: id, Notice: $"El PIN nuevo se enviará a {familia.Email}.");
    }

    // ---- Habitantes ----------------------------------------------------------------------

    public async Task<PadronResult> CreateHabitanteAsync(UserSession session, Guid familiaId, HabitanteForm form, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        form = NormalizeHabitante(form);
        if (ValidateHabitante(form) is { } error)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familia = await db.Set<LocalFamilia>().FindAsync([familiaId], ct);
        if (familia is null)
        {
            return PadronResult.Fail("Elija la familia del habitante.");
        }
        if (!familia.IsActive)
        {
            return PadronResult.Fail("La familia está dada de baja; reactívela antes de agregar integrantes.");
        }

        var habitante = NewHabitante(familiaId, form);
        db.Record(habitante, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: habitante.Id);
    }

    public async Task<PadronResult> UpdateHabitanteAsync(UserSession session, Guid id, Guid familiaId, HabitanteForm form, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        form = NormalizeHabitante(form);
        if (ValidateHabitante(form) is { } error)
        {
            return PadronResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var habitante = await db.Set<LocalHabitante>().FindAsync([id], ct);
        if (habitante is null)
        {
            return PadronResult.Fail("Habitante no encontrado.");
        }

        string? notice = null;
        if (familiaId != habitante.FamiliaId)
        {
            if (await db.Set<LocalFamilia>().FindAsync([familiaId], ct) is not { IsActive: true })
            {
                return PadronResult.Fail("No se puede pasar a una familia dada de baja.");
            }
            notice = await ReleaseHeadAsync(db, habitante);
            habitante.FamiliaId = familiaId;
        }

        Apply(habitante, form);
        db.Record(habitante, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: id, Notice: notice);
    }

    // ---- Baja lógica y reactivación (CDU5) -----------------------------------------------

    /// <summary>
    /// Da de baja sin borrar. Con adeudo y sin <paramref name="confirmDebt"/> pide confirmación.
    /// La baja de una vivienda da de baja a sus familias, y la de una familia a sus integrantes.
    /// </summary>
    public async Task<PadronResult> DeactivateAsync(UserSession session, string entity, Guid id, string? reason, bool confirmDebt = false, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        reason = Clean(reason);
        if (reason?.Length > MaxReasonLength)
        {
            return PadronResult.Fail($"El motivo es demasiado largo (máximo {MaxReasonLength} caracteres).");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var record = await FindAsync(db, entity, id, ct);
        if (record is null)
        {
            return PadronResult.Fail("Registro no encontrado.");
        }
        if (!record.IsActive)
        {
            return PadronResult.Fail(Describe(record, "ya está dada de baja.", "ya está dado de baja."));
        }

        var owed = record switch
        {
            LocalVivienda v => await debts.OwedByViviendaAsync(v.Id, ct),
            LocalFamilia f => await debts.OwedByFamiliaAsync(f.Id, ct),
            _ => 0,
        };
        var notices = new List<string>();
        if (owed > 0)
        {
            if (!confirmDebt)
            {
                return PadronResult.Confirm(ConfirmationKind.Debt,
                    Describe(record, $"tiene un adeudo de {Money(owed)}. ¿Darla de baja de todos modos?", $"tiene un adeudo de {Money(owed)}."));
            }
            notices.Add($"Se dio de baja con un adeudo de {Money(owed)}; el adeudo se conserva.");
        }

        MarkInactive(record, reason);
        record.ConfirmDebt = owed > 0 && confirmDebt;
        db.Record(record, SyncOp.Update);

        var (familias, habitantes) = await CascadeDeactivationAsync(db, record, ct);
        if (familias > 0)
        {
            notices.Add($"También se dieron de baja {familias} familia(s) de esta vivienda.");
        }
        if (habitantes > 0)
        {
            notices.Add($"También se dieron de baja {habitantes} integrante(s).");
        }
        if (record is LocalHabitante habitante && await ReleaseHeadAsync(db, habitante) is { } headNotice)
        {
            notices.Add(headNotice);
        }

        await db.SaveChangesAsync(ct);
        return new PadronResult(true, Id: id, Notice: notices.Count == 0 ? null : string.Join(" ", notices));
    }

    public async Task<PadronResult> ActivateAsync(UserSession session, string entity, Guid id, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var record = await FindAsync(db, entity, id, ct);
        if (record is null)
        {
            return PadronResult.Fail("Registro no encontrado.");
        }
        if (record.IsActive)
        {
            return PadronResult.Fail(Describe(record, "ya está activa.", "ya está activo."));
        }
        if (record is LocalFamilia f && await db.Set<LocalVivienda>().FindAsync([f.ViviendaId], ct) is not { IsActive: true })
        {
            return PadronResult.Fail("Primero reactive la vivienda de esta familia.");
        }
        if (record is LocalHabitante h && await db.Set<LocalFamilia>().FindAsync([h.FamiliaId], ct) is not { IsActive: true })
        {
            return PadronResult.Fail("Primero reactive la familia de este habitante.");
        }
        if (record is LocalFamilia familia && await db.Set<LocalVivienda>().FindAsync([familia.ViviendaId], ct) is { } casa
            && await FitsErrorAsync(db, casa, await PaquetesAsync(db, ct), ct) is { } full)
        {
            return PadronResult.Fail(full);
        }

        MarkActive(record);
        db.Record(record, SyncOp.Update);
        await CascadeActivationAsync(db, record, ct);
        await db.SaveChangesAsync(ct);

        return new PadronResult(true, Id: id);
    }

    /// <summary>
    /// Quita del equipo un alta que el servidor rechazó (nunca existió en el servidor), junto con
    /// lo que se registró dentro de ella y tampoco se aceptó.
    /// </summary>
    public async Task<PadronResult> DiscardRejectedAsync(UserSession session, string entity, Guid id, CancellationToken ct = default)
    {
        EnsureCanRegister(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await IsRejectedCreateAsync(db, entity, id, ct))
        {
            return PadronResult.Fail("Solo se puede descartar un alta que el servidor no aceptó.");
        }

        var familiaIds = entity switch
        {
            LocalVivienda.Entity => await db.Set<LocalFamilia>().Where(f => f.ViviendaId == id).Select(f => f.Id).ToListAsync(ct),
            LocalFamilia.Entity => [id],
            _ => [],
        };
        var habitanteIds = await db.Set<LocalHabitante>().Where(h => familiaIds.Contains(h.FamiliaId)).Select(h => h.Id).ToListAsync(ct);

        foreach (var child in familiaIds.Where(f => f != id))
        {
            if (!await IsRejectedCreateAsync(db, LocalFamilia.Entity, child, ct))
            {
                return PadronResult.Fail("Esta vivienda tiene familias que sí se guardaron en el servidor; no se puede descartar.");
            }
        }
        foreach (var child in habitanteIds)
        {
            if (!await IsRejectedCreateAsync(db, LocalHabitante.Entity, child, ct))
            {
                return PadronResult.Fail("Tiene integrantes que sí se guardaron en el servidor; no se puede descartar.");
            }
        }

        if (entity == LocalHabitante.Entity)
        {
            habitanteIds.Add(id);
        }
        await db.Set<LocalFamilia>().Where(f => f.HeadId != null && habitanteIds.Contains(f.HeadId.Value))
            .ExecuteUpdateAsync(u => u.SetProperty(f => f.HeadId, (Guid?)null), ct);
        await db.Set<LocalHabitante>().Where(h => habitanteIds.Contains(h.Id)).ExecuteDeleteAsync(ct);
        await db.Set<LocalFamilia>().Where(f => familiaIds.Contains(f.Id)).ExecuteDeleteAsync(ct);
        await db.Set<LocalVivienda>().Where(v => v.Id == id).ExecuteDeleteAsync(ct);

        return new PadronResult(true);
    }

    // ---- Reglas compartidas --------------------------------------------------------------

    /// <summary>
    /// Llave para reconocer el mismo domicilio escrito de otra forma: sin acentos, sin signos y
    /// sin espacios de más ("C. Hidalgo #10" y "c hidalgo 10" son iguales). Igual que el servidor.
    /// </summary>
    public static string AddressKey(string address, string? neighborhood) => DuplicateKey($"{address} {neighborhood}");

    /// <summary>
    /// Para detectar repetidos (domicilios, categorías): como la búsqueda pero también ñ = n, para no
    /// tener "Baños" y "Banos" por separado. Así se guardó siempre la clave del domicilio.
    /// </summary>
    public static string DuplicateKey(string? text) => SearchKey(text).Replace('ñ', 'n');

    /// <summary>Texto en minúsculas, sin acentos ni signos, para comparar y buscar.</summary>
    public static string SearchKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        // Sin acentos ni mayúsculas ("González" = "gonzalez" = "GONZALEZ"), pero la ñ se queda:
        // "Peña" no es "Pena".
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormC))
        {
            if (c == 'ñ')
            {
                builder.Append(c);
                continue;
            }
            foreach (var d in c.ToString().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(d) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                builder.Append(d is >= 'a' and <= 'z' or >= '0' and <= '9' ? d : ' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// ¿Cada palabra buscada es el inicio de alguna palabra del texto? Sin importar mayúsculas,
    /// acentos ni el orden: "lopez jose" y "jos lop" encuentran a "José López Ruiz"; "juarez 1"
    /// encuentra "Juárez 1" y "Juárez 12", no "Juárez 21".
    /// </summary>
    public static bool SearchMatches(string? search, string? text)
    {
        var words = SearchKey(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var key = SearchKey(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => key.Any(k => k.StartsWith(w, StringComparison.Ordinal)));
    }

    public static string Money(long cents) => (cents < 0 ? "-$" : "$") + (Math.Abs(cents) / 100m).ToString("N2", CultureInfo.InvariantCulture);

    public static string? ValidateVivienda(string address) => address.Length switch
    {
        0 => "El domicilio (calle y número) es obligatorio.",
        < 3 => "Escriba el domicilio completo.",
        _ => null,
    };

    /// <summary>Correo de la familia: vacío se permite aquí (lo pide el formulario de alta); si se escribe, válido.</summary>
    public static string? ValidateEmail(string? email)
    {
        var clean = NormalizeEmail(email);
        return clean switch
        {
            null => null,
            { Length: > 190 } => "El correo es demasiado largo.",
            _ when !Registration.IsEmail(clean) || !clean.Contains('.', StringComparison.Ordinal) => "Escriba un correo válido, por ejemplo familia@gmail.com.",
            _ => null,
        };
    }

    public static string? NormalizeEmail(string? email)
    {
        var clean = email?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(clean) ? null : clean;
    }

    public static string? ValidateFamilyName(string? name) => (name?.Length ?? 0) switch
    {
        0 => "El nombre de la familia es obligatorio.",
        < 2 => "Escriba el nombre de la familia.",
        _ => null,
    };

    /// <summary>Cuota especial opcional en pesos; vacía = paga la normal.</summary>
    private const string CuotaEspecialSoloAdmin = "Solo el administrador pone o cambia la cuota especial de una familia.";

    public static string? ValidateCuotaEspecial(string? text, out long? cents)
    {
        cents = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        cents = Cuotas.CuotasDirectory.ParseMoney(text);
        return cents is null or <= 0 ? "Escriba la cuota especial en pesos (por ejemplo 300) o déjela vacía." : null;
    }

    public static string? ValidateHabitante(HabitanteForm form)
    {
        if (form.GivenNames.Length == 0)
        {
            return "El nombre es obligatorio.";
        }
        if (form.PaternalSurname.Length == 0)
        {
            return "El apellido paterno es obligatorio.";
        }
        if (form.Phone is { Length: > 0 and not Registration.PhoneDigits })
        {
            return "El teléfono debe tener 10 dígitos (o déjelo vacío).";
        }

        return null;
    }

    public static HabitanteForm NormalizeHabitante(HabitanteForm form)
    {
        var phone = Registration.NormalizePhone(form.Phone ?? "");
        return new HabitanteForm(
            Registration.Clean(form.GivenNames),
            Registration.Clean(form.PaternalSurname),
            Clean(form.MaternalSurname),
            phone.Length == 0 ? null : phone,
            NormalizeEmail(form.Email));
    }

    // ---- Apoyo ---------------------------------------------------------------------------

    private static string? Clean(string? value)
    {
        var clean = Registration.Clean(value);
        return clean.Length == 0 ? null : clean;
    }

    private static bool Matches(PadronStatus status, PadronRecord r) => status switch
    {
        PadronStatus.Active => r.IsActive,
        PadronStatus.Inactive => !r.IsActive,
        _ => true,
    };

    private static async Task<PadronPage<TRow>> PageAsync<TRecord, TRow>(SinaguaDbContext db, string entity, List<TRecord> filtered, int page,
        Func<TRecord, Guid> idOf, Func<TRecord, RowState, string?, TRow> toRow, CancellationToken ct)
    {
        var total = filtered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = filtered.Skip((page - 1) * PageSize).Take(PageSize).ToList();

        var ids = items.Select(idOf).ToList();
        var latest = (await db.Outbox.AsNoTracking()
                .Where(o => o.Entity == entity && ids.Contains(o.EntityId))
                .ToListAsync(ct))
            .GroupBy(o => o.EntityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First());

        var rows = items.Select(item =>
        {
            if (!latest.TryGetValue(idOf(item), out var m))
            {
                return toRow(item, RowState.Synced, null);
            }

            return m.Status switch
            {
                OutboxStatus.Pending => toRow(item, RowState.Pending, "Guardado en este equipo; se enviará cuando haya internet."),
                OutboxStatus.Rejected => toRow(item, RowState.Rejected, m.RejectionMessage),
                _ => toRow(item, RowState.Synced, m.ServerNotices),
            };
        }).ToList();

        return new PadronPage<TRow>(rows, page, totalPages, total);
    }

    private static async Task<List<Paquete>> PaquetesAsync(SinaguaDbContext db, CancellationToken ct)
        => (await db.Set<LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.Paquetes ?? Paquete.Defaults();

    /// <summary>Una casa no puede tener más familias activas de las que permite su paquete.</summary>
    private static async Task<string?> FitsErrorAsync(SinaguaDbContext db, LocalVivienda vivienda, IReadOnlyList<Paquete> paquetes, CancellationToken ct)
    {
        if (paquetes.FirstOrDefault(p => p.Id == vivienda.PaqueteId) is not { } paquete)
        {
            return null;
        }
        var viven = await db.Set<LocalFamilia>().CountAsync(f => f.ViviendaId == vivienda.Id && f.IsActive, ct);

        return viven >= paquete.Familias
            ? $"{vivienda.Label} tiene el {paquete.Name}, que permite hasta {paquete.Familias} familia(s). Cambie el paquete de la casa para registrar otra."
            : null;
    }

    private static LocalVivienda NewVivienda(string address, string? neighborhood, string? reference) => new()
    {
        Address = address,
        Neighborhood = neighborhood,
        Reference = reference,
        AddressKey = AddressKey(address, neighborhood),
    };

    private static LocalHabitante NewHabitante(Guid familiaId, HabitanteForm form)
    {
        var habitante = new LocalHabitante { FamiliaId = familiaId };
        Apply(habitante, form);
        return habitante;
    }

    private static void Apply(LocalHabitante habitante, HabitanteForm form)
    {
        habitante.GivenNames = form.GivenNames;
        habitante.PaternalSurname = form.PaternalSurname;
        habitante.MaternalSurname = form.MaternalSurname;
        habitante.Phone = form.Phone;
        habitante.Name = form.FullName;
    }

    private static async Task<LocalVivienda?> FindViviendaAsync(SinaguaDbContext db, Guid? viviendaId, string address, string? neighborhood, CancellationToken ct)
    {
        if (viviendaId is { } id)
        {
            return await db.Set<LocalVivienda>().FirstOrDefaultAsync(v => v.Id == id && v.IsActive, ct);
        }

        var key = AddressKey(Clean(address) ?? "", Clean(neighborhood));
        return key.Length == 0 ? null : await db.Set<LocalVivienda>().FirstOrDefaultAsync(v => v.AddressKey == key && v.IsActive, ct);
    }

    private static async Task<string?> SharedAddressMessageAsync(SinaguaDbContext db, LocalVivienda vivienda, CancellationToken ct)
    {
        var names = (await db.Set<LocalFamilia>().Where(f => f.ViviendaId == vivienda.Id && f.IsActive).Select(f => f.Name).ToListAsync(ct))
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return names.Count == 0 ? null : $"En {vivienda.Label} ya vive: {string.Join(", ", names)}. ¿Registrar otra familia en la misma casa?";
    }

    private static async Task<PadronRecord?> FindAsync(SinaguaDbContext db, string entity, Guid id, CancellationToken ct) => entity switch
    {
        LocalVivienda.Entity => await db.Set<LocalVivienda>().FindAsync([id], ct),
        LocalFamilia.Entity => await db.Set<LocalFamilia>().FindAsync([id], ct),
        LocalHabitante.Entity => await db.Set<LocalHabitante>().FindAsync([id], ct),
        _ => null,
    };

    private static string Describe(PadronRecord record, string feminine, string masculine) => record switch
    {
        LocalVivienda v => $"La vivienda {v.Label} {feminine}",
        LocalFamilia f => $"La familia {f.Name} {feminine}",
        LocalHabitante h => $"{h.Name} {masculine}",
        _ => "",
    };

    private static void MarkInactive(PadronRecord record, string? reason)
    {
        record.IsActive = false;
        record.DeactivatedAt = DateTimeOffset.UtcNow;
        record.DeactivationReason = reason;
    }

    private static void MarkActive(PadronRecord record)
    {
        record.IsActive = true;
        record.DeactivatedAt = null;
        record.DeactivationReason = null;
    }

    private static async Task<(int Familias, int Habitantes)> CascadeDeactivationAsync(SinaguaDbContext db, PadronRecord record, CancellationToken ct)
    {
        var familias = record switch
        {
            LocalVivienda v => await db.Set<LocalFamilia>().Where(f => f.ViviendaId == v.Id && f.IsActive).ToListAsync(ct),
            LocalFamilia f => [f],
            _ => [],
        };

        int familiasCount = 0, habitantesCount = 0;
        foreach (var familia in familias)
        {
            if (familia != record)
            {
                MarkInactive(familia, CascadeVivienda);
                familiasCount++;
            }
            foreach (var habitante in await db.Set<LocalHabitante>().Where(h => h.FamiliaId == familia.Id && h.IsActive).ToListAsync(ct))
            {
                MarkInactive(habitante, CascadeFamilia);
                habitantesCount++;
            }
        }

        return (familiasCount, habitantesCount);
    }

    private static async Task CascadeActivationAsync(SinaguaDbContext db, PadronRecord record, CancellationToken ct)
    {
        var familias = record switch
        {
            LocalVivienda v => await db.Set<LocalFamilia>().Where(f => f.ViviendaId == v.Id && !f.IsActive && f.DeactivationReason == CascadeVivienda).ToListAsync(ct),
            LocalFamilia f => [f],
            _ => [],
        };

        foreach (var familia in familias)
        {
            if (familia != record)
            {
                MarkActive(familia);
            }
            foreach (var habitante in await db.Set<LocalHabitante>().Where(h => h.FamiliaId == familia.Id && !h.IsActive && h.DeactivationReason == CascadeFamilia).ToListAsync(ct))
            {
                MarkActive(habitante);
            }
        }
    }

    /// <summary>Si el habitante era titular, su familia se queda sin titular (el servidor hace lo mismo).</summary>
    private static async Task<string?> ReleaseHeadAsync(SinaguaDbContext db, LocalHabitante habitante)
    {
        var familia = await db.Set<LocalFamilia>().FindAsync(habitante.FamiliaId);
        if (familia?.HeadId != habitante.Id)
        {
            return null;
        }

        familia.HeadId = null;
        return $"La familia {familia.Name} se quedó sin titular; elija uno nuevo.";
    }

    private static async Task<bool> IsRejectedCreateAsync(SinaguaDbContext db, string entity, Guid id, CancellationToken ct)
    {
        var messages = await db.Outbox.Where(o => o.Entity == entity && o.EntityId == id).ToListAsync(ct);
        return messages.Count > 0 && messages.All(m => m.Status == OutboxStatus.Rejected) && messages.Any(m => m.Op == SyncOp.Create);
    }

    /// <summary>El administrador gestiona todo el padrón; el cobrador registra titulares y corrige sus datos.</summary>
    public static bool CanRegister(UserSession session) => session.Panel is Panels.Admin or Panels.Cobrador;

    /// <summary>Dar de baja, reactivar y la cuota especial: solo el administrador.</summary>
    public static bool CanManage(UserSession session) => session.Panel == Panels.Admin;

    private static void EnsureCanRegister(UserSession session)
    {
        if (!CanRegister(session))
        {
            throw new UnauthorizedAccessException("Solo el administrador o el cobrador registran titulares.");
        }
    }

    private static void EnsureAdmin(UserSession session)
    {
        if (!CanManage(session))
        {
            throw new UnauthorizedAccessException("Solo el administrador da de baja o reactiva registros del padrón.");
        }
    }
}
