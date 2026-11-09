using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Users;

namespace Sinagua.Core.Cuotas;

public record CuotaRow(LocalCuota Cuota, bool IsCurrent, bool IsFuture, bool InUse, RowState State, string? Message);

public record PeriodoRow(LocalPeriodo Periodo, int Cargos, int Voided, long TotalCents, RowState State, string? Message);

public record CargoRow(LocalCargo Cargo, string FamiliaName, string ViviendaLabel, RowState State, string? Message);

/// <summary>Monto que se propone al asignar un mes; fijo si el mes ya se asignó.</summary>
public record MonthAmount(long? Cents, bool Fixed);

/// <summary>Lo que pasará al generar un mes, para confirmarlo antes.</summary>
public record GenerationPreview(int Year, int Month, LocalCuota? Cuota, int Missing, long TotalCents, bool AlreadyGenerated)
{
    public bool CanGenerate => Cuota is not null && Missing > 0;
}

public record CuotaResult(bool Success, string? Error = null, Guid? Id = null, string? Notice = null)
{
    public static CuotaResult Fail(string error) => new(false, error);
}

/// <summary>
/// Cuotas y cargos en el escritorio (M5), sin esperar a la red. Generar un mes encola una
/// sola mutación ("periodos"); los cargos se calculan aquí con los mismos ids que usará el
/// servidor, que los crea y los manda de regreso.
/// </summary>
public class CuotasDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    public const int PageSize = 20;
    public const long MaxCents = 10_000_000;

    /// <summary>Se puede generar hasta este número de meses adelante.</summary>
    public const int MonthsAhead = 12;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    // ---- Cuotas --------------------------------------------------------------------------

    public async Task<IReadOnlyList<CuotaRow>> ListCuotasAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cuotas = await db.Set<LocalCuota>().AsNoTracking().OrderByDescending(c => c.ValidFrom).ToListAsync(ct);
        var used = (await db.Set<LocalPeriodo>().AsNoTracking().Select(p => p.CuotaId).ToListAsync(ct)).ToHashSet();
        var states = await StatesAsync(db, LocalCuota.Entity, cuotas.Select(c => c.Id), ct);
        var today = Today();
        var current = cuotas.FirstOrDefault(c => string.CompareOrdinal(c.ValidFrom, today) <= 0);

        return cuotas.Select(c =>
        {
            var (state, message) = states.GetValueOrDefault(c.Id, (RowState.Synced, null));
            return new CuotaRow(c, c == current, string.CompareOrdinal(c.ValidFrom, today) > 0, used.Contains(c.Id), state, message);
        }).ToList();
    }

    public async Task<CuotaResult> CreateCuotaAsync(UserSession session, string amount, int year, int month, string? note, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (ValidateCuota(amount, year, month, note, out var cents) is { } error)
        {
            return CuotaResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var validFrom = Months.FirstDay(year, month);
        if (await db.Set<LocalCuota>().AnyAsync(c => c.ValidFrom == validFrom, ct))
        {
            return CuotaResult.Fail($"Ya hay una cuota que empieza en {Months.Label(year, month)}.");
        }

        var cuota = new LocalCuota { AmountCents = cents, ValidFrom = validFrom, Note = Clean(note) };
        db.Record(cuota, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        return new CuotaResult(true, Id: cuota.Id);
    }

    public async Task<CuotaResult> UpdateCuotaAsync(UserSession session, Guid id, string amount, int year, int month, string? note, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (ValidateCuota(amount, year, month, note, out var cents) is { } error)
        {
            return CuotaResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cuota = await db.Set<LocalCuota>().FindAsync([id], ct);
        if (cuota is null)
        {
            return CuotaResult.Fail("Cuota no encontrada.");
        }

        var validFrom = Months.FirstDay(year, month);
        var changesMoney = cuota.AmountCents != cents || cuota.ValidFrom != validFrom;
        if (changesMoney && await db.Set<LocalPeriodo>().AnyAsync(p => p.CuotaId == id, ct))
        {
            return CuotaResult.Fail("Ya se generaron cargos con esta cuota. Para cambiar el monto, registre una cuota nueva a partir de otro mes.");
        }
        if (validFrom != cuota.ValidFrom && await db.Set<LocalCuota>().AnyAsync(c => c.ValidFrom == validFrom && c.Id != id, ct))
        {
            return CuotaResult.Fail($"Ya hay una cuota que empieza en {Months.Label(year, month)}.");
        }

        cuota.AmountCents = cents;
        cuota.ValidFrom = validFrom;
        cuota.Note = Clean(note);
        db.Record(cuota, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new CuotaResult(true, Id: id);
    }

    /// <summary>Cuota vigente en un mes: la de fecha más reciente que no sea posterior a ese mes.</summary>
    public static async Task<LocalCuota?> CuotaForAsync(SinaguaDbContext db, int year, int month, CancellationToken ct = default)
    {
        var first = Months.FirstDay(year, month);
        return await db.Set<LocalCuota>()
            .Where(c => string.Compare(c.ValidFrom, first) <= 0)
            .OrderByDescending(c => c.ValidFrom)
            .FirstOrDefaultAsync(ct);
    }

    // ---- Generación ----------------------------------------------------------------------

    public async Task<GenerationPreview> PreviewAsync(UserSession session, int year, int month, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var periodo = await db.Set<LocalPeriodo>().AsNoTracking().FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct);
        var cuota = periodo is null ? await CuotaForAsync(db, year, month, ct) : await db.Set<LocalCuota>().FindAsync([periodo.CuotaId], ct);
        var amount = periodo?.AmountCents ?? cuota?.AmountCents ?? 0;
        var missing = await MissingFamiliasAsync(db, periodo?.Id, ct);
        var total = missing.Sum(m => m.Amount ?? amount);

        return new GenerationPreview(year, month, cuota, missing.Count, total, periodo is not null);
    }

    /// <summary>
    /// Genera el cargo del mes para cada familia activa que no lo tenga. Se puede repetir para
    /// agregar a las familias nuevas.
    /// </summary>
    public async Task<CuotaResult> GenerateAsync(UserSession session, int year, int month, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (ValidateMonth(year, month) is { } monthError)
        {
            return CuotaResult.Fail(monthError);
        }
        if (session.CommunityId is not { } communityId)
        {
            return CuotaResult.Fail("Esta acción es solo para usuarios de una comunidad.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var periodo = await db.Set<LocalPeriodo>().FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct);
        if (periodo is null)
        {
            var cuota = await CuotaForAsync(db, year, month, ct);
            if (cuota is null)
            {
                return CuotaResult.Fail($"No hay una cuota vigente para {Months.Label(year, month)}. Registre primero la cuota.");
            }
            periodo = new LocalPeriodo { Id = CuotaIds.Periodo(communityId, year, month), Year = year, Month = month, CuotaId = cuota.Id, AmountCents = cuota.AmountCents };
        }

        var missing = await MissingFamiliasAsync(db, periodo.Id, ct);
        if (missing.Count == 0)
        {
            return CuotaResult.Fail($"Todas las familias activas ya tienen su cargo de {periodo.Label}.");
        }
        long total = 0;

        // Una sola mutación: el servidor genera los mismos cargos y los manda de regreso.
        db.Record(periodo, db.Entry(periodo).State == EntityState.Detached ? SyncOp.Create : SyncOp.Update);
        foreach (var (familiaId, amount) in missing)
        {
            var cents = amount ?? periodo.AmountCents;
            db.Add(new LocalCargo
            {
                Id = CuotaIds.Cargo(periodo.Id, familiaId),
                PeriodoId = periodo.Id,
                FamiliaId = familiaId,
                Year = year,
                Month = month,
                AmountCents = cents,
            });
            total += cents;
        }
        await db.SaveChangesAsync(ct);

        return new CuotaResult(true, Id: periodo.Id,
            Notice: $"Se generaron {missing.Count} cargo(s) de {periodo.Label} por {PadronDirectory.Money(total)}.");
    }

    /// <summary>
    /// "Asignar la cuota del mes": deja el monto como cuota de ese mes (si cambió, registra una
    /// cuota a partir de ese mes) y genera los cargos de las familias activas que no lo tengan.
    /// </summary>
    public async Task<CuotaResult> AssignMonthAsync(UserSession session, int year, int month, string amount, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        if (ValidateMonth(year, month) is { } monthError)
        {
            return CuotaResult.Fail(monthError);
        }

        var cents = ParseMoney(amount);
        if (string.IsNullOrWhiteSpace(amount))
        {
            return CuotaResult.Fail("Escriba el monto de la cuota del mes.");
        }
        if (cents is null or <= 0)
        {
            return CuotaResult.Fail("Escriba el monto en pesos, por ejemplo 150 o 150.50.");
        }

        LocalPeriodo? periodo;
        LocalCuota? current;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            periodo = await db.Set<LocalPeriodo>().AsNoTracking().FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct);
            current = periodo is null ? await CuotaForAsync(db, year, month, ct) : null;
            if (periodo is not null && periodo.AmountCents != cents)
            {
                return CuotaResult.Fail($"{Months.Capitalized(year, month)} ya se asignó con {PadronDirectory.Money(periodo.AmountCents)} por familia; ese monto ya no cambia.");
            }
        }

        if (periodo is null && current?.AmountCents != cents)
        {
            // El monto cambia desde este mes.
            var first = Months.FirstDay(year, month);
            var change = current?.ValidFrom == first
                ? await UpdateCuotaAsync(session, current.Id, amount, year, month, current.Note, ct)
                : await CreateCuotaAsync(session, amount, year, month, null, ct);
            if (!change.Success)
            {
                return change;
            }
        }

        return await GenerateAsync(session, year, month, ct);
    }

    /// <summary>Monto que se propone para el mes: el de la cuota vigente, o el ya asignado.</summary>
    public async Task<MonthAmount> SuggestedAmountAsync(int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Set<LocalPeriodo>().AsNoTracking().FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct) is { } periodo)
        {
            return new MonthAmount(periodo.AmountCents, true);
        }

        var cuota = await CuotaForAsync(db, year, month, ct)
            ?? await db.Set<LocalCuota>().OrderByDescending(c => c.ValidFrom).FirstOrDefaultAsync(ct);
        return new MonthAmount(cuota?.AmountCents, false);
    }

    // ---- Multas --------------------------------------------------------------------------

    /// <summary>Asigna una multa (motivo y monto) a cada familia elegida, en un mes.</summary>
    public async Task<CuotaResult> CreateMultasAsync(UserSession session, IReadOnlyCollection<Guid> familiaIds, string description, string amount, int year, int month, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        description = Clean(description) ?? "";
        var cents = ParseMoney(amount);
        if (familiaIds.Count == 0)
        {
            return CuotaResult.Fail("Elija al menos una familia.");
        }
        if (description.Length < 3)
        {
            return CuotaResult.Fail("Escriba el motivo de la multa.");
        }
        if (description.Length > 190)
        {
            return CuotaResult.Fail("El motivo es demasiado largo (máximo 190 caracteres).");
        }
        if (string.IsNullOrWhiteSpace(amount))
        {
            return CuotaResult.Fail("El monto de la multa es obligatorio.");
        }
        if (cents is null or <= 0 or > MaxCents)
        {
            return CuotaResult.Fail("Escriba el monto en pesos, por ejemplo 100 o 100.50.");
        }
        if (ValidateMonth(year, month) is { } monthError)
        {
            return CuotaResult.Fail(monthError);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        foreach (var familiaId in familiaIds.Distinct())
        {
            if (await db.Set<LocalFamilia>().FindAsync([familiaId], ct) is not { IsActive: true })
            {
                return CuotaResult.Fail("Una de las familias está dada de baja.");
            }
            db.Record(new LocalCargo
            {
                FamiliaId = familiaId,
                Concept = LocalCargo.Multa,
                Description = description,
                Year = year,
                Month = month,
                AmountCents = cents.Value,
            }, SyncOp.Create);
        }
        await db.SaveChangesAsync(ct);

        var count = familiaIds.Distinct().Count();
        return new CuotaResult(true, Notice: count == 1
            ? $"Multa de {PadronDirectory.Money(cents.Value)} asignada."
            : $"Multa de {PadronDirectory.Money(cents.Value)} asignada a {count} familias.");
    }

    public async Task<PadronPage<CargoRow>> ListMultasAsync(UserSession session, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familias = await db.Set<LocalFamilia>().AsNoTracking().ToDictionaryAsync(f => f.Id, ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);

        string NameOf(LocalCargo c) => familias.TryGetValue(c.FamiliaId, out var f) ? f.Name : "(familia sin descargar)";
        string LabelOf(LocalCargo c) => familias.TryGetValue(c.FamiliaId, out var f) && viviendas.TryGetValue(f.ViviendaId, out var v) ? v.Label : "";

        var multas = (await db.Set<LocalCargo>().AsNoTracking().Where(c => c.Concept == LocalCargo.Multa).ToListAsync(ct))
            .Where(c => PadronDirectory.SearchMatches(search, $"{NameOf(c)} {LabelOf(c)} {c.Description}"))
            .OrderByDescending(c => c.Year).ThenByDescending(c => c.Month).ThenByDescending(c => c.CreatedAt)
            .ToList();

        var total = multas.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = multas.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var states = await StatesAsync(db, LocalCargo.Entity, items.Select(c => c.Id), ct);

        return new PadronPage<CargoRow>(items.Select(c =>
        {
            var (state, message) = states.GetValueOrDefault(c.Id, (RowState.Synced, null));
            return new CargoRow(c, NameOf(c), LabelOf(c), state, message);
        }).ToList(), page, totalPages, total);
    }

    // ---- Consultas -----------------------------------------------------------------------

    public async Task<PadronPage<PeriodoRow>> ListPeriodosAsync(UserSession session, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var periodos = await db.Set<LocalPeriodo>().AsNoTracking().OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).ToListAsync(ct);
        var total = periodos.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = periodos.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var ids = items.Select(p => p.Id).ToList();
        var stats = (await db.Set<LocalCargo>().AsNoTracking().Where(c => c.PeriodoId != null && ids.Contains(c.PeriodoId.Value)).ToListAsync(ct)).ToLookup(c => c.PeriodoId!.Value);
        var states = await StatesAsync(db, LocalPeriodo.Entity, ids, ct);

        var rows = items.Select(p =>
        {
            var cargos = stats[p.Id].ToList();
            var (state, message) = states.GetValueOrDefault(p.Id, (RowState.Synced, null));
            return new PeriodoRow(p, cargos.Count, cargos.Count(c => c.IsVoided), cargos.Where(c => !c.IsVoided).Sum(c => c.AmountCents), state, message);
        }).ToList();

        return new PadronPage<PeriodoRow>(rows, page, totalPages, total);
    }

    public async Task<PadronPage<CargoRow>> ListCargosAsync(UserSession session, Guid periodoId, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familias = await db.Set<LocalFamilia>().AsNoTracking().ToDictionaryAsync(f => f.Id, ct);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().ToDictionaryAsync(v => v.Id, ct);

        string NameOf(LocalCargo c) => familias.TryGetValue(c.FamiliaId, out var f) ? f.Name : "(familia sin descargar)";
        string LabelOf(LocalCargo c) => familias.TryGetValue(c.FamiliaId, out var f) && viviendas.TryGetValue(f.ViviendaId, out var v) ? v.Label : "";

        var cargos = (await db.Set<LocalCargo>().AsNoTracking().Where(c => c.PeriodoId == periodoId).ToListAsync(ct))
            .Where(c => PadronDirectory.SearchMatches(search, $"{NameOf(c)} {LabelOf(c)}"))
            .OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var total = cargos.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = cargos.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var states = await StatesAsync(db, LocalCargo.Entity, items.Select(c => c.Id), ct);

        var rows = items.Select(c =>
        {
            var (state, message) = states.GetValueOrDefault(c.Id, (RowState.Synced, null));
            return new CargoRow(c, NameOf(c), LabelOf(c), state, message);
        }).ToList();

        return new PadronPage<CargoRow>(rows, page, totalPages, total);
    }

    /// <summary>Cargos de una familia por mes (base de la cuadrícula de cobro de M7).</summary>
    public async Task<IReadOnlyList<LocalCargo>> CargosForFamiliaAsync(Guid familiaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Set<LocalCargo>().AsNoTracking().Where(c => c.FamiliaId == familiaId)
            .OrderBy(c => c.Year).ThenBy(c => c.Month).ToListAsync(ct);
    }

    // ---- Reglas --------------------------------------------------------------------------

    /// <summary>"150", "150.50", "$1,500.00" → centavos; null si no es un monto válido.</summary>
    public static long? ParseMoney(string? text)
    {
        var clean = (text ?? "").Replace("$", "").Replace(",", "").Replace(" ", "").Trim();
        if (!decimal.TryParse(clean, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || decimal.Round(value, 2) != value)
        {
            return null;
        }

        return (long)(value * 100);
    }

    public string? ValidateMonth(int year, int month)
    {
        var now = _time.GetLocalNow();
        var max = new DateTime(now.Year, now.Month, 1).AddMonths(MonthsAhead);
        return month is < 1 or > 12 || year < 2000 || new DateTime(year, month, 1) > max
            ? $"Elija un mes válido (hasta {MonthsAhead} meses adelante)."
            : null;
    }

    private static string? ValidateCuota(string amount, int year, int month, string? note, out long cents)
    {
        cents = ParseMoney(amount) ?? -1;
        if (string.IsNullOrWhiteSpace(amount))
        {
            return "El monto de la cuota es obligatorio.";
        }
        if (cents < 0)
        {
            return "Escriba el monto en pesos, por ejemplo 150 o 150.50.";
        }
        if (cents == 0)
        {
            return "El monto debe ser mayor a cero.";
        }
        if (cents > MaxCents)
        {
            return "El monto es demasiado alto.";
        }
        if (month is < 1 or > 12 || year < 2000)
        {
            return "Indique desde qué mes aplica la cuota.";
        }

        return Clean(note)?.Length > 190 ? "La nota es demasiado larga (máximo 190 caracteres)." : null;
    }

    /// <summary>
    /// Familias a las que falta generar la cuota y su monto propio (la especial de la familia, o la
    /// de su paquete; null = la cuota del mes). Las casas con paquete pagan una sola cuota, a nombre
    /// de su familia titular (la primera por nombre y, si empatan, por id, igual que el servidor); las casas sin paquete, una por
    /// familia. Una casa que ya tiene cargo en el periodo se omite.
    /// </summary>
    /// <summary>La familia a cuyo nombre se carga la cuota de una casa con paquete (mismo criterio que el servidor).</summary>
    public static LocalFamilia FamiliaTitular(IEnumerable<LocalFamilia> casa)
        => casa.OrderBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Id.ToString(), StringComparer.Ordinal).First();

    private static async Task<List<(Guid FamiliaId, long? Amount)>> MissingFamiliasAsync(SinaguaDbContext db, Guid? periodoId, CancellationToken ct)
    {
        var charged = periodoId is { } id
            ? await db.Set<LocalCargo>().Where(c => c.PeriodoId == id).Select(c => c.FamiliaId).ToListAsync(ct)
            : [];
        var paquetes = ((await db.Set<LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.Paquetes ?? Paquete.Defaults()).ToDictionary(p => p.Id);
        var viviendas = await db.Set<LocalVivienda>().AsNoTracking().Where(v => v.IsActive).ToDictionaryAsync(v => v.Id, ct);
        var activas = await db.Set<LocalFamilia>().AsNoTracking().Where(f => f.IsActive).ToListAsync(ct);
        var casasCobradas = (await db.Set<LocalFamilia>().Where(f => charged.Contains(f.Id)).Select(f => f.ViviendaId).ToListAsync(ct)).ToHashSet();

        var result = new List<(Guid, long?)>();
        foreach (var casa in activas.GroupBy(f => f.ViviendaId))
        {
            var paquete = viviendas.TryGetValue(casa.Key, out var v) && v.PaqueteId is { } pid && paquetes.TryGetValue(pid, out var p) ? p : null;
            if (paquete is null)
            {
                result.AddRange(casa.Where(f => !charged.Contains(f.Id)).Select(f => (f.Id, f.CuotaEspecialCents)));
                continue;
            }
            if (casasCobradas.Contains(casa.Key))
            {
                continue;
            }

            var titular = FamiliaTitular(casa);
            result.Add((titular.Id, titular.CuotaEspecialCents ?? paquete.CuotaCents));
        }

        return result;
    }

    private static async Task<Dictionary<Guid, (RowState, string?)>> StatesAsync(SinaguaDbContext db, string entity, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        return (await db.Outbox.AsNoTracking().Where(o => o.Entity == entity && list.Contains(o.EntityId)).ToListAsync(ct))
            .GroupBy(o => o.EntityId)
            .ToDictionary(g => g.Key, g =>
            {
                var m = g.OrderByDescending(o => o.Sequence).First();
                return m.Status switch
                {
                    OutboxStatus.Pending => (RowState.Pending, (string?)"Guardado en este equipo; se enviará cuando haya internet."),
                    OutboxStatus.Rejected => (RowState.Rejected, m.RejectionMessage),
                    _ => (RowState.Synced, m.ServerNotices),
                };
            });
    }

    private string Today()
    {
        var now = _time.GetLocalNow();
        return Months.FirstDay(now.Year, now.Month);
    }

    private static string? Clean(string? value)
    {
        var clean = Registration.Clean(value);
        return clean.Length == 0 ? null : clean;
    }

    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador gestiona cuotas y cargos.");
        }
    }
}

/// <summary>Adeudo = cargos (cuotas y multas) sin anular y sin un pago vigente en el equipo.</summary>
public class CargoDebts(IDbContextFactory<SinaguaDbContext> dbFactory) : IDebtLookup
{
    public async Task<long> OwedByFamiliaAsync(Guid familiaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await Cobranza.CobranzaDirectory.OwedByFamiliaAsync(db, ct)).GetValueOrDefault(familiaId).Cents;
    }

    public async Task<long> OwedByViviendaAsync(Guid viviendaId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familias = await db.Set<LocalFamilia>().Where(f => f.ViviendaId == viviendaId).Select(f => f.Id).ToListAsync(ct);
        var owed = await Cobranza.CobranzaDirectory.OwedByFamiliaAsync(db, ct);
        return familias.Sum(f => owed.GetValueOrDefault(f).Cents);
    }
}
