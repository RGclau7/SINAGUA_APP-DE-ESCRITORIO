using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Cobranza;

/// <summary>Un cargo liquidado completo por un pago.</summary>
public record PagoLine(
    [property: JsonPropertyName("cargo_id")] Guid CargoId,
    [property: JsonPropertyName("amount_cents")] long AmountCents);

/// <summary>
/// Pago con folio de una familia (M7): liquida completos uno o varios cargos. Movimiento: no se
/// edita; si está mal, el administrador lo anula con motivo y sus cargos vuelven a quedar por pagar.
/// </summary>
public class LocalPago : VoidableMovement
{
    public const string Entity = "pagos";

    public override string SyncEntityName => Entity;

    public Guid FamiliaId { get; set; }

    public Guid ViviendaId { get; set; }

    /// <summary>Quien recibió el dinero.</summary>
    public Guid CobradorId { get; set; }

    [JsonIgnore]
    public string? CobradorName { get; set; }

    public string Folio { get; set; } = "";

    public long TotalCents { get; set; }

    public DateTimeOffset PaidAt { get; set; }

    /// <summary>Cobradores que había al emitir el recibo (se imprimen en él).</summary>
    public string? Cobradores { get; set; }

    /// <summary>Meses pagados por adelantado: el servidor crea su cargo. Solo viaja en la mutación.</summary>
    [NotMapped]
    [JsonPropertyName("advance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AdvanceMonth>? Advance { get; set; }

    /// <summary>Detalle guardado en la tabla local; viaja como "lines".</summary>
    [JsonIgnore]
    public string LinesJson { get; set; } = "[]";

    [NotMapped]
    public List<PagoLine> Lines
    {
        get => JsonSerializer.Deserialize<List<PagoLine>>(LinesJson) ?? [];
        set => LinesJson = JsonSerializer.Serialize(value);
    }
}

public record AdvanceMonth([property: JsonPropertyName("year")] int Year, [property: JsonPropertyName("month")] int Month);

public enum CellStatus
{
    PorPagar,
    Pagado,
    Anulado,
}

/// <summary>Una celda de la cuadrícula: la cuota de un mes o una multa.</summary>
/// <summary>Una celda de la cuadrícula: la cuota de un mes o una multa. IsAdvance: mes futuro que aún no se carga.</summary>
public record CargoCell(LocalCargo Cargo, string Label, string ShortLabel, CellStatus Status, string? Folio, bool IsAdvance = false);

/// <summary>Un titular para cobrar: cuánto debe, cuántas cosas pendientes (de ellas, multas) y desde qué periodo.</summary>
public record FamiliaCobro(Guid Id, string Name, string? HeadName, string? HeadPhone, long OwedCents, int PendingCount, int Multas = 0, string? Desde = null);

/// <summary>Filtro de la lista de cobro: todos, solo los que deben (el que más debe primero) o los que están al corriente.</summary>
public enum CobroFiltro
{
    Todos,
    Deben,
    AlCorriente,
}

public record ViviendaCobro(LocalVivienda Vivienda, IReadOnlyList<FamiliaCobro> Familias);

/// <summary>Una familia en la lista de cobro (con su domicilio).</summary>
/// <param name="Comparten">Otros titulares de la misma casa (pagan juntos la cuota del paquete).</param>
/// <param name="Coincide">Si se encontró por otro titular de la casa, su nombre.</param>
public record CobroRow(LocalVivienda Vivienda, FamiliaCobro Familia, string? Comparten = null, string? Coincide = null);

public record ReciboLine(string Concept, long AmountCents);

/// <summary>Números para la pantalla de Inicio.</summary>
public record CobranzaResumen(int Titulares, int ConAdeudo, long PorCobrarCents, int RecibosHoy, long CobradoHoyCents);

public record Recibo(Guid PagoId, string Folio, DateTimeOffset PaidAt, string Familia, string Domicilio, string? Titular, string? Cobrador,
    IReadOnlyList<ReciboLine> Lines, long TotalCents, bool IsVoided, string? VoidReason, RowState State, string? Message, string? Cobradores = null,
    string? Paquete = null);

public record PayResult(bool Success, string? Error = null, Recibo? Recibo = null)
{
    public static PayResult Fail(string error) => new(false, error);
}

/// <summary>
/// Cobranza en el escritorio (M7), también sin conexión: buscar el domicilio, elegir la familia,
/// marcar en la cuadrícula los meses y multas que paga (cada uno completo, también meses por
/// adelantado hasta el máximo de la comunidad) y emitir el recibo con el folio del equipo.
/// Administrador y cobradores cobran a todos. El servidor vuelve a validar al sincronizar.
/// </summary>
public class CobranzaDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, FolioService folios, TimeProvider? time = null)
{
    public const int PageSize = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Familias con su domicilio (todas para el administrador; las de sus viviendas para el cobrador).</summary>
    public async Task<PadronPage<CobroRow>> SearchAsync(UserSession session, string? search = null, int page = 1, CobroFiltro filtro = CobroFiltro.Todos,
        CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var allowed = await AllowedViviendasAsync(db, session, ct);
        var viviendas = (await db.Viviendas.AsNoTracking().Where(v => v.IsActive).ToListAsync(ct))
            .Where(v => allowed is null || allowed.Contains(v.Id))
            .ToDictionary(v => v.Id);
        var habitantes = await db.Habitantes.AsNoTracking().ToDictionaryAsync(h => h.Id, ct);
        // Ya no se registran integrantes: la casa se encuentra por sus titulares (uno por familia).
        var titularDe = habitantes.Values.Where(h => h.IsActive).ToDictionary(h => h.Id);
        IEnumerable<LocalHabitante> TitularesDe(LocalFamilia f) => f.HeadId is { } h && titularDe.TryGetValue(h, out var t) ? [t] : [];
        var pendientes = await PendientesAsync(db, ct);
        var paquetes = ((await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.Paquetes ?? Comunidad.Paquete.Defaults())
            .Select(p => p.Id).ToHashSet();

        // Una casa con paquete paga UNA cuota completa, a nombre de su familia titular: aparece una
        // sola vez y se encuentra por cualquiera de sus titulares o integrantes. Las demás familias de
        // esa casa solo aparecen si tienen algo propio por pagar (por ejemplo, una multa).
        var rowsAll = new List<(CobroRow Row, string Text)>();
        foreach (var casa in (await db.Familias.AsNoTracking().Where(f => f.IsActive).ToListAsync(ct))
                     .Where(f => viviendas.ContainsKey(f.ViviendaId)).GroupBy(f => f.ViviendaId))
        {
            var vivienda = viviendas[casa.Key];
            var conPaquete = vivienda.PaqueteId is { } pid && paquetes.Contains(pid) && casa.Count() > 1;
            var pagadora = conPaquete ? Cuotas.CuotasDirectory.FamiliaTitular(casa) : null;
            string HeadOf(LocalFamilia f) => habitantes.TryGetValue(f.HeadId ?? Guid.Empty, out var h) ? h.Name : f.Name;
            foreach (var f in casa)
            {
                if (pagadora is not null && f.Id != pagadora.Id && !pendientes[f.Id].Any())
                {
                    continue;
                }
                habitantes.TryGetValue(f.HeadId ?? Guid.Empty, out var head);
                var miembros = f.Id == pagadora?.Id ? casa.SelectMany(TitularesDe).ToList() : TitularesDe(f).ToList();
                var otros = f.Id == pagadora?.Id ? string.Join(", ", casa.Where(x => x.Id != f.Id).Select(HeadOf)) : null;
                var text = $"{vivienda.Label} {vivienda.Reference} {f.Name} {head?.Name} "
                    + string.Join(' ', (f.Id == pagadora?.Id ? casa.ToList() : new List<LocalFamilia> { f }).Select(x => x.Name)) + " " + string.Join(' ', miembros.Select(m => m.Name));
                var coincide = string.IsNullOrWhiteSpace(search) || PadronDirectory.SearchMatches(search, $"{vivienda.Label} {vivienda.Reference} {f.Name} {head?.Name}")
                    ? null
                    : miembros.FirstOrDefault(m => PadronDirectory.SearchMatches(search, m.Name))?.Name;
                rowsAll.Add((new CobroRow(vivienda, Cobro(f, head, pendientes[f.Id]), string.IsNullOrEmpty(otros) ? null : otros, coincide), text));
            }
        }

        var filtered = rowsAll
            .Where(x => PadronDirectory.SearchMatches(search, x.Text))
            .Select(x => x.Row)
            .Where(r => filtro switch
            {
                CobroFiltro.Deben => r.Familia.OwedCents > 0,
                CobroFiltro.AlCorriente => r.Familia.OwedCents == 0,
                _ => true,
            });
        var rows = (filtro == CobroFiltro.Deben
                ? filtered.OrderByDescending(r => r.Familia.OwedCents).ThenBy(r => r.Familia.HeadName ?? r.Familia.Name, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderBy(r => r.Vivienda.Address, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Familia.Name, StringComparer.CurrentCultureIgnoreCase))
            .ToList();

        var total = rows.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PadronPage<CobroRow>(rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total);
    }

    /// <summary>La fila de cobro de un titular (para abrir su cuadrícula desde Inicio).</summary>
    public async Task<CobroRow?> RowAsync(UserSession session, Guid familiaId, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familia = await db.Familias.AsNoTracking().FirstOrDefaultAsync(f => f.Id == familiaId, ct);
        var vivienda = familia is null ? null : await db.Viviendas.AsNoTracking().FirstOrDefaultAsync(v => v.Id == familia.ViviendaId, ct);
        if (familia is null || vivienda is null)
        {
            return null;
        }

        var head = familia.HeadId is { } h ? await db.Habitantes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == h, ct) : null;
        return new CobroRow(vivienda, Cobro(familia, head, (await PendientesAsync(db, ct))[familiaId]));
    }

    private static FamiliaCobro Cobro(LocalFamilia f, LocalHabitante? head, IEnumerable<LocalCargo> pendientes)
    {
        var cargos = pendientes.OrderBy(c => c.Year).ThenBy(c => c.Month).ToList();
        var desde = cargos.Count == 0 ? null : Comunidad.Calendario.Label(cargos[0].Year, cargos[0].Month, cargos[0].Meses);
        return new FamiliaCobro(f.Id, f.Name, head?.Name, head?.Phone, cargos.Sum(c => c.AmountCents), cargos.Count, cargos.Count(c => c.IsMulta), desde);
    }

    /// <summary>Cargos sin anular y sin pago, por familia.</summary>
    private static async Task<ILookup<Guid, LocalCargo>> PendientesAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var paid = await PaidFoliosAsync(db, ct);
        return (await db.Cargos.AsNoTracking().Where(c => c.VoidedAt == null).ToListAsync(ct))
            .Where(c => !paid.ContainsKey(c.Id))
            .ToLookup(c => c.FamiliaId);
    }

    /// <summary>La cuadrícula de la familia: cada cuota y multa con su estado.</summary>
    public async Task<IReadOnlyList<CargoCell>> CellsAsync(UserSession session, Guid familiaId, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await EnsureFamiliaAllowedAsync(db, session, familiaId, ct);
        var paid = await PaidFoliosAsync(db, ct);
        var cargos = await db.Cargos.AsNoTracking().Where(c => c.FamiliaId == familiaId).ToListAsync(ct);

        return cargos
            .Select(c => new CargoCell(c, Label(c), ShortLabel(c),
                c.IsVoided ? CellStatus.Anulado : paid.ContainsKey(c.Id) ? CellStatus.Pagado : CellStatus.PorPagar,
                paid.GetValueOrDefault(c.Id)))
            .Concat(await AdvanceCellsAsync(db, session, familiaId, cargos, ct))
            .OrderBy(c => c.Cargo.Year).ThenBy(c => c.Cargo.Month).ThenBy(c => c.Cargo.IsMulta)
            .ToList();
    }

    /// <summary>
    /// Meses que todavía no tienen su cargo (el actual, si aún no se descargó, y hasta el máximo
    /// por adelantado de la comunidad), para poder pagarlos ya. Su cargo se crea al cobrarlos.
    /// </summary>
    private async Task<List<CargoCell>> AdvanceCellsAsync(SinaguaDbContext db, UserSession session, Guid familiaId, List<LocalCargo> cargos, CancellationToken ct)
    {
        if (session.CommunityId is not { } community)
        {
            return [];
        }

        var ajustes = await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct) ?? new Comunidad.LocalAjustes();
        var familia = await db.Familias.AsNoTracking().FirstOrDefaultAsync(f => f.Id == familiaId, ct);
        if (familia is null || !familia.IsActive)
        {
            return [];
        }

        // Casa con paquete: se paga una cuota por casa, a nombre de su familia titular, y con el precio
        // del paquete (no la cuota general de la comunidad).
        var vivienda = await db.Viviendas.AsNoTracking().FirstOrDefaultAsync(v => v.Id == familia.ViviendaId, ct);
        var paquete = vivienda?.PaqueteId is { } pid ? ajustes.Paquetes.FirstOrDefault(p => p.Id == pid) : null;
        if (paquete is not null)
        {
            var casa = await db.Familias.AsNoTracking().Where(f => f.ViviendaId == familia.ViviendaId && f.IsActive).ToListAsync(ct);
            if (casa.Count > 1 && CuotasDirectory.FamiliaTitular(casa).Id != familia.Id)
            {
                return [];
            }
        }

        var now = _time.GetLocalNow();
        var meses = Math.Max(1, ajustes.PeriodicidadMeses);
        var currentStart = new DateTime(now.Year, Comunidad.Calendario.Inicio(now.Month, meses), 1);
        var cells = new List<CargoCell>();
        for (var i = 0; i <= ajustes.MesesAdelanto; i++)
        {
            var month = currentStart.AddMonths(i * meses);
            if (cargos.Any(c => !c.IsMulta && c.Year == month.Year && c.Month == month.Month))
            {
                continue;
            }

            var periodoId = CuotaIds.Periodo(community, month.Year, month.Month);
            var amount = familia.CuotaEspecialCents
                ?? paquete?.CuotaCents
                ?? (await db.Periodos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodoId, ct))?.AmountCents
                ?? Comunidad.AjustesDirectory.CuotaFor(ajustes, month.Year, month.Month)
                ?? (await CuotasDirectory.CuotaForAsync(db, month.Year, month.Month, ct))?.AmountCents;
            if (amount is not { } cents)
            {
                continue;
            }

            var cargo = new LocalCargo
            {
                Id = CuotaIds.Cargo(periodoId, familiaId),
                PeriodoId = periodoId,
                FamiliaId = familiaId,
                Concept = LocalCargo.Cuota,
                Year = month.Year,
                Month = month.Month,
                Meses = meses,
                AmountCents = cents,
            };
            cells.Add(new CargoCell(cargo, Label(cargo), ShortLabel(cargo), CellStatus.PorPagar, null, IsAdvance: true));
        }

        return cells;
    }

    /// <summary>Cobra completos los cargos elegidos y devuelve el recibo con su folio.</summary>
    public async Task<PayResult> PayAsync(UserSession session, Guid familiaId, IReadOnlyCollection<Guid> cargoIds, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        if (cargoIds.Count == 0)
        {
            return PayResult.Fail("Marque al menos un mes o multa para cobrar.");
        }

        await using (var check = await dbFactory.CreateDbContextAsync(ct))
        {
            if (await check.GetSettingAsync(SettingKeys.ReceiptPrefix, ct) is null)
            {
                return PayResult.Fail("Este equipo todavía no tiene folios: conéctese a internet una vez y sincronice.");
            }
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var familia = await db.Familias.FindAsync([familiaId], ct);
        if (familia is null || !await IsAllowedAsync(db, session, familia.ViviendaId, ct))
        {
            return PayResult.Fail("Esta vivienda no está asignada a usted.");
        }

        // Si la comunidad solo cobra en sus días de pago, fuera de ellos no se recibe.
        var ajustesHoy = await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct);
        if (ajustesHoy is { CobroFueraDeDias: false } && !Comunidad.Calendario.EsDiaDePago(ajustesHoy.DiasPago, _time.GetLocalNow().Date))
        {
            return PayResult.Fail($"Hoy no es día de cobro. Se cobra {Comunidad.Calendario.DescribeDias(ajustesHoy.DiasPago)} de cada mes.");
        }

        var ids = cargoIds.Distinct().ToList();
        var cargos = await db.Cargos.Where(c => ids.Contains(c.Id)).ToListAsync(ct);

        // Meses que aún no tienen cargo (adelantos): se crean aquí con el mismo id que en el servidor.
        var advance = (await AdvanceCellsAsync(db, session, familiaId, await db.Cargos.AsNoTracking().Where(c => c.FamiliaId == familiaId).ToListAsync(ct), ct))
            .Where(c => ids.Contains(c.Cargo.Id) && cargos.All(x => x.Id != c.Cargo.Id))
            .Select(c => c.Cargo)
            .ToList();
        foreach (var cargo in advance)
        {
            db.Cargos.Add(cargo);
            cargos.Add(cargo);
        }
        if (cargos.Count != ids.Count || cargos.Any(c => c.FamiliaId != familiaId))
        {
            return PayResult.Fail("Los cargos elegidos no son de esta familia.");
        }
        if (cargos.FirstOrDefault(c => c.IsVoided) is { } voided)
        {
            return PayResult.Fail($"{Label(voided)} está anulado; ya no se cobra.");
        }
        var paid = await PaidFoliosAsync(db, ct);
        if (cargos.FirstOrDefault(c => paid.ContainsKey(c.Id)) is { } already)
        {
            return PayResult.Fail($"{Label(already)} ya se pagó con el folio {paid[already.Id]}.");
        }

        var pago = new LocalPago
        {
            FamiliaId = familiaId,
            ViviendaId = familia.ViviendaId,
            CobradorId = session.UserId,
            CobradorName = session.Name,
            Folio = await folios.NextAsync(ct),
            PaidAt = _time.GetUtcNow(),
            // Sin pagos parciales: cada cargo se paga por su monto completo.
            Lines = Ordered(cargos).Select(c => new PagoLine(c.Id, c.AmountCents)).ToList(),
            TotalCents = cargos.Sum(c => c.AmountCents),
            Advance = advance.Count == 0 ? null : advance.Select(c => new AdvanceMonth(c.Year, c.Month)).ToList(),
            Cobradores = await CobradoresAsync(db, ct),
        };
        db.Record(pago, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        return new PayResult(true, Recibo: await ReceiptAsync(session, pago.Id, ct));
    }

    public async Task<CobranzaResumen> ResumenAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var owed = await OwedByFamiliaAsync(db, ct);
        var activas = await db.Familias.AsNoTracking().Where(f => f.IsActive).Select(f => f.Id).ToListAsync(ct);
        var today = _time.GetLocalNow().Date;
        var hoy = (await db.Set<LocalPago>().AsNoTracking().Where(p => p.VoidedAt == null).ToListAsync(ct))
            .Where(p => p.PaidAt.ToLocalTime().Date == today && (session.Panel == Panels.Admin || p.CobradorId == session.UserId))
            .ToList();
        var deben = activas.Where(id => owed.GetValueOrDefault(id).Cents > 0).ToList();
        return new CobranzaResumen(activas.Count, deben.Count, deben.Sum(id => owed[id].Cents), hoy.Count, hoy.Sum(p => p.TotalCents));
    }

    public async Task<Recibo?> ReceiptAsync(UserSession session, Guid pagoId, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pago = await db.Set<LocalPago>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pagoId, ct);
        return pago is null ? null : (await ReceiptsAsync(db, [pago], ct))[0];
    }

    /// <summary>Recibos, el más reciente primero (el cobrador ve solo los que él cobró).</summary>
    public async Task<PadronPage<Recibo>> ListRecibosAsync(UserSession session, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureCanCollect(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pagos = await db.Set<LocalPago>().AsNoTracking()
            .Where(p => session.Panel == Panels.Admin || p.CobradorId == session.UserId)
            .ToListAsync(ct);
        var recibos = (await ReceiptsAsync(db, pagos, ct))
            .Where(r => PadronDirectory.SearchMatches(search, $"{r.Folio} {r.Familia} {r.Domicilio} {r.Titular}"))
            .OrderByDescending(r => r.PaidAt)
            .ToList();

        var total = recibos.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PadronPage<Recibo>(recibos.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, totalPages, total);
    }

    // ---- Reglas compartidas --------------------------------------------------------------

    /// <summary>Nombres de los cobradores de la comunidad ahora (van impresos en el recibo).</summary>
    private static async Task<string?> CobradoresAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var ajustes = await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct);
        var names = ajustes?.Cobradores.ToList() ?? [];
        if (names.Count == 0)
        {
            names = await db.Users.AsNoTracking().Where(u => u.Role == Panels.Cobrador && u.IsActive).OrderBy(u => u.Name).Select(u => u.Name).ToListAsync(ct);
        }

        return names.Count == 0 ? null : string.Join(", ", names);
    }

    /// <summary>Cargos con un pago vigente en el equipo → folio.</summary>
    public static async Task<Dictionary<Guid, string>> PaidFoliosAsync(SinaguaDbContext db, CancellationToken ct = default)
    {
        var paid = new Dictionary<Guid, string>();
        foreach (var pago in await db.Set<LocalPago>().AsNoTracking().Where(p => p.VoidedAt == null).ToListAsync(ct))
        {
            foreach (var line in pago.Lines)
            {
                paid[line.CargoId] = pago.Folio;
            }
        }

        return paid;
    }

    /// <summary>Lo que debe cada familia (cargos sin anular y sin pago) y cuántos son.</summary>
    public static async Task<Dictionary<Guid, (long Cents, int Count)>> OwedByFamiliaAsync(SinaguaDbContext db, CancellationToken ct = default)
    {
        var paid = await PaidFoliosAsync(db, ct);
        return (await db.Cargos.AsNoTracking().Where(c => c.VoidedAt == null).ToListAsync(ct))
            .Where(c => !paid.ContainsKey(c.Id))
            .GroupBy(c => c.FamiliaId)
            .ToDictionary(g => g.Key, g => (g.Sum(c => c.AmountCents), g.Count()));
    }

    /// <summary>"Cuota de octubre 2026" o "Multa: No asistió a la faena (octubre 2026)".</summary>
    public static string Label(LocalCargo c)
    {
        var periodo = Comunidad.Calendario.Label(c.Year, c.Month, c.Meses);
        return c.IsMulta ? $"Multa: {c.Description} ({periodo})" : $"Cuota de {periodo}";
    }

    /// <summary>"Oct 2026", "Oct–Nov 2026" o "Multa · Oct 2026".</summary>
    public static string ShortLabel(LocalCargo c)
    {
        var label = Comunidad.Calendario.Short(c.Year, c.Month, c.Meses);
        return c.IsMulta ? $"Multa · {label}" : label;
    }

    private static IEnumerable<LocalCargo> Ordered(IEnumerable<LocalCargo> cargos)
        => cargos.OrderBy(c => c.Year).ThenBy(c => c.Month).ThenBy(c => c.IsMulta);

    private static async Task<List<Recibo>> ReceiptsAsync(SinaguaDbContext db, IReadOnlyList<LocalPago> pagos, CancellationToken ct)
    {
        var familias = await db.Familias.AsNoTracking().ToDictionaryAsync(f => f.Id, ct);
        var viviendas = await db.Viviendas.AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        var habitantes = await db.Habitantes.AsNoTracking().ToDictionaryAsync(h => h.Id, ct);
        var cargos = await db.Cargos.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var paquetes = ((await db.Set<Comunidad.LocalAjustes>().AsNoTracking().FirstOrDefaultAsync(ct))?.Paquetes ?? Comunidad.Paquete.Defaults())
            .ToDictionary(p => p.Id);
        var ids = pagos.Select(p => p.Id).ToList();
        var latest = (await db.Outbox.AsNoTracking().Where(o => o.Entity == LocalPago.Entity && ids.Contains(o.EntityId)).ToListAsync(ct))
            .GroupBy(o => o.EntityId).ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First());

        return pagos.Select(p =>
        {
            familias.TryGetValue(p.FamiliaId, out var familia);
            viviendas.TryGetValue(p.ViviendaId, out var vivienda);
            habitantes.TryGetValue(familia?.HeadId ?? Guid.Empty, out var head);
            var lines = p.Lines.Select(l => new ReciboLine(cargos.TryGetValue(l.CargoId, out var c) ? Label(c) : "Cargo", l.AmountCents)).ToList();
            var (state, message) = latest.TryGetValue(p.Id, out var m)
                ? m.Status switch
                {
                    OutboxStatus.Pending => (RowState.Pending, "Guardado en este equipo; se enviará cuando haya internet."),
                    OutboxStatus.Rejected => (RowState.Rejected, m.RejectionMessage),
                    _ => (RowState.Synced, (string?)null),
                }
                : (RowState.Synced, null);
            return new Recibo(p.Id, p.Folio, p.PaidAt, familia?.Name ?? "(familia)", vivienda?.Label ?? "", head?.Name,
                p.CobradorName ?? users.GetValueOrDefault(p.CobradorId), lines, p.TotalCents, p.IsVoided, p.VoidReason, state, message, p.Cobradores,
                vivienda?.PaqueteId is { } pid && paquetes.TryGetValue(pid, out var paq)
                    ? $"{paq.Name} · hasta {paq.Familias} {(paq.Familias == 1 ? "familia" : "familias")} · cuota completa de la casa"
                    : null);
        }).ToList();
    }

    /// <summary>La gente va con el cobrador a pagar: administrador y cobradores ven a todos (null = sin límite).</summary>
    private static Task<HashSet<Guid>?> AllowedViviendasAsync(SinaguaDbContext db, UserSession session, CancellationToken ct)
        => Task.FromResult<HashSet<Guid>?>(null);

    private static async Task<bool> IsAllowedAsync(SinaguaDbContext db, UserSession session, Guid viviendaId, CancellationToken ct)
        => (await AllowedViviendasAsync(db, session, ct)) is not { } allowed || allowed.Contains(viviendaId);

    private static async Task EnsureFamiliaAllowedAsync(SinaguaDbContext db, UserSession session, Guid familiaId, CancellationToken ct)
    {
        var familia = await db.Familias.AsNoTracking().FirstOrDefaultAsync(f => f.Id == familiaId, ct);
        if (familia is null || !await IsAllowedAsync(db, session, familia.ViviendaId, ct))
        {
            throw new UnauthorizedAccessException("Esta vivienda no está asignada a usted.");
        }
    }

    private static void EnsureCanCollect(UserSession session)
    {
        if (session.Panel is not (Panels.Admin or Panels.Cobrador))
        {
            throw new UnauthorizedAccessException("Solo el administrador y los cobradores cobran.");
        }
    }
}

/// <summary>Aplica la versión del servidor de cada pago (con su detalle).</summary>
public class PagosChangeApplier : IChangeApplier
{
    public string Entity => LocalPago.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, Api.ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } p)
        {
            return;
        }

        var pago = await db.Set<LocalPago>().FindAsync([change.EntityId], ct);
        if (pago is null)
        {
            pago = new LocalPago { Id = change.EntityId };
            db.Add(pago);
        }

        string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTimeOffset? Date(string name) => DateTimeOffset.TryParse(Text(name), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;

        pago.FamiliaId = Guid.TryParse(Text("familia_id"), out var f) ? f : pago.FamiliaId;
        pago.ViviendaId = Guid.TryParse(Text("vivienda_id"), out var v) ? v : pago.ViviendaId;
        pago.CobradorId = Guid.TryParse(Text("cobrador_id"), out var c) ? c : pago.CobradorId;
        pago.CobradorName = Text("cobrador_name") ?? pago.CobradorName;
        pago.Cobradores = Text("cobradores") ?? pago.Cobradores;
        pago.Folio = Text("folio") ?? pago.Folio;
        pago.TotalCents = p.TryGetProperty("total_cents", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt64() : pago.TotalCents;
        pago.PaidAt = Date("paid_at") ?? pago.PaidAt;
        if (p.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
        {
            pago.Lines = JsonSerializer.Deserialize<List<PagoLine>>(lines.GetRawText()) ?? [];
        }
        pago.VoidedAt = Date("voided_at");
        pago.VoidedBy = Guid.TryParse(Text("voided_by"), out var by) ? by : null;
        pago.VoidReason = Text("void_reason");
        pago.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => db.Set<LocalPago>().ExecuteDeleteAsync(ct);
}
