using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Entregas;
using Sinagua.Core.Gastos;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Padron;

namespace Sinagua.Core.Reportes;

/// <summary>Una tabla de un reporte. Widths son proporciones; Right marca las columnas de importes.</summary>
public record ReporteTabla(string? Titulo, string[] Columnas, float[] Anchos, bool[] Derecha, IReadOnlyList<string[]> Filas, string[]? Total = null);

/// <summary>Un reporte listo para imprimir: datos de resumen y tablas.</summary>
public record Reporte(string Titulo, string Periodo, IReadOnlyList<(string Etiqueta, string Valor)> Resumen, IReadOnlyList<ReporteTabla> Tablas, string? Nota = null)
{
    public string FileName => $"{Titulo} {Periodo.Replace('/', '-')}.pdf";
}

public enum TipoReporte
{
    /// <summary>Lo que entró y salió en el periodo y cuánto hay en cada fondo.</summary>
    Resumen,

    /// <summary>Por cada persona que cobró: cobrado, entregado y por entregar.</summary>
    Cobradores,

    /// <summary>Titulares que deben, del que más debe al que menos.</summary>
    Adeudos,

    /// <summary>Cada gasto del periodo con su fondo y si tiene comprobante.</summary>
    Gastos,

    /// <summary>Cada ingreso extra del periodo.</summary>
    Ingresos,
}

/// <summary>
/// Reportes (M12), hechos en el equipo con lo sincronizado y también sin conexión: resumen del
/// periodo por fondo, cobranza por cobrador, adeudos, gastos e ingresos extras. Solo el
/// administrador; el cobrador imprime su corte en Entregas.
/// </summary>
public class ReportesDirectory(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    public async Task<Reporte> CreateAsync(UserSession session, TipoReporte tipo, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador genera reportes.");
        }
        if (hasta < desde)
        {
            (desde, hasta) = (hasta, desde);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var periodo = Periodo(desde, hasta);
        return tipo switch
        {
            TipoReporte.Resumen => await ResumenAsync(db, desde, hasta, periodo, ct),
            TipoReporte.Cobradores => await CobradoresAsync(db, desde, hasta, periodo, ct),
            TipoReporte.Adeudos => await AdeudosAsync(db, ct),
            TipoReporte.Gastos => await GastosAsync(db, desde, hasta, periodo, ct),
            _ => await IngresosAsync(db, desde, hasta, periodo, ct),
        };
    }

    /// <summary>"Octubre 2026", "01/10/2026 al 15/10/2026" o "Año 2026".</summary>
    public static string Periodo(DateOnly desde, DateOnly hasta)
    {
        if (desde.Day == 1 && hasta == desde.AddMonths(1).AddDays(-1))
        {
            return Months.Capitalized(desde.Year, desde.Month);
        }
        if (desde == new DateOnly(desde.Year, 1, 1) && hasta == new DateOnly(desde.Year, 12, 31))
        {
            return $"Año {desde.Year}";
        }
        return $"{desde:dd/MM/yyyy} al {hasta:dd/MM/yyyy}";
    }

    private static bool InRange(DateTimeOffset when, DateOnly desde, DateOnly hasta)
    {
        var day = DateOnly.FromDateTime(when.ToLocalTime().DateTime);
        return day >= desde && day <= hasta;
    }

    private static bool InRange(string date, DateOnly desde, DateOnly hasta)
        => DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d >= desde && d <= hasta;

    private static string M(long cents) => PadronDirectory.Money(cents);

    private static async Task<List<LocalPago>> PagosAsync(SinaguaDbContext db, DateOnly desde, DateOnly hasta, CancellationToken ct)
        => (await db.Set<LocalPago>().AsNoTracking().Where(p => p.VoidedAt == null).ToListAsync(ct))
            .Where(p => InRange(p.PaidAt, desde, hasta)).ToList();

    private static async Task<Reporte> ResumenAsync(SinaguaDbContext db, DateOnly desde, DateOnly hasta, string periodo, CancellationToken ct)
    {
        var pagos = await PagosAsync(db, desde, hasta, ct);
        var cargos = await db.Set<LocalCargo>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var lines = pagos.SelectMany(p => p.Lines).ToList();
        var multas = lines.Where(l => cargos.TryGetValue(l.CargoId, out var c) && c.IsMulta).Sum(l => l.AmountCents);
        var cuotas = pagos.Sum(p => p.TotalCents) - multas;

        var categorias = await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var ingresos = (await db.Set<LocalIngreso>().AsNoTracking().Where(i => i.VoidedAt == null).ToListAsync(ct))
            .Where(i => InRange(i.ReceivedOn, desde, hasta)).ToList();
        var gastos = (await db.Set<LocalGasto>().AsNoTracking().Where(g => g.VoidedAt == null).ToListAsync(ct))
            .Where(g => InRange(g.SpentOn, desde, hasta)).ToList();
        string Fondo(Guid? id) => id is { } x ? categorias.GetValueOrDefault(x) ?? "(fondo sin descargar)" : GastosDirectory.CuotasFondo;

        var entradas = new List<string[]>
        {
            new[] { "Cuotas del agua", $"{pagos.Count} recibo(s)", M(cuotas) },
            new[] { "Multas cobradas", "", M(multas) },
        };
        entradas.AddRange(ingresos.GroupBy(i => i.CategoriaId).OrderBy(g => Fondo(g.Key))
            .Select(g => new[] { Fondo(g.Key), $"{g.Count()} ingreso(s)", M(g.Sum(i => i.AmountCents)) }));
        var totalEntradas = pagos.Sum(p => p.TotalCents) + ingresos.Sum(i => i.AmountCents);

        var salidas = gastos.GroupBy(g => g.FondoId).OrderBy(g => Fondo(g.Key))
            .Select(g => new[] { Fondo(g.Key), $"{g.Count()} gasto(s)", M(g.Sum(x => x.AmountCents)) }).ToList();
        var totalSalidas = gastos.Sum(g => g.AmountCents);

        var fondos = await GastosDirectory.FondosAsync(db, ct);
        return new Reporte("Resumen del periodo", periodo,
            [("Entró", M(totalEntradas)), ("Salió", M(totalSalidas)), ("Diferencia del periodo", M(totalEntradas - totalSalidas)),
             ("Saldo actual de todos los fondos", M(fondos.Sum(f => f.SaldoCents)))],
            [
                new ReporteTabla("Entradas", ["CONCEPTO", "DETALLE", "IMPORTE"], [3, 2, 1.4f], [false, false, true], entradas, ["Total", "", M(totalEntradas)]),
                new ReporteTabla("Salidas (gastos por fondo)", ["FONDO", "DETALLE", "IMPORTE"], [3, 2, 1.4f], [false, false, true], salidas, ["Total", "", M(totalSalidas)]),
                new ReporteTabla("Saldo actual por fondo", ["FONDO", "ENTRÓ", "SALIÓ", "SALDO"], [3, 1.4f, 1.4f, 1.4f], [false, true, true, true],
                    fondos.Select(f => new[] { f.Name, M(f.EntradasCents), M(f.SalidasCents), M(f.SaldoCents) }).ToList(),
                    ["Total", M(fondos.Sum(f => f.EntradasCents)), M(fondos.Sum(f => f.SalidasCents)), M(fondos.Sum(f => f.SaldoCents))]),
            ],
            "El saldo actual cuenta todo lo registrado hasta hoy, no solo el periodo. Lo anulado no cuenta.");
    }

    private static async Task<Reporte> CobradoresAsync(SinaguaDbContext db, DateOnly desde, DateOnly hasta, string periodo, CancellationToken ct)
    {
        var names = await EntregasDirectory.NamesAsync(db, ct);
        var pagos = await PagosAsync(db, desde, hasta, ct);
        var entregas = (await db.Set<LocalEntrega>().AsNoTracking().Where(e => e.VoidedAt == null).ToListAsync(ct))
            .Where(e => InRange(e.ReceivedAt, desde, hasta)).ToList();
        // Por entregar hoy: lo cobrado sin entregar menos los gastos del cobrador aún sin descontar.
        var pendiente = (await EntregasDirectory.PorEntregarAsync(db, ct)).Select(p => (Id: p.CobradorId, Cents: p.TotalCents))
            .Concat((await EntregasDirectory.GastosPorDescontarAsync(db, null, ct)).Select(g => (Id: g.RecordedBy, Cents: -g.AmountCents)))
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Cents));

        var personas = pagos.Select(p => p.CobradorId).Concat(entregas.Select(e => e.CobradorId)).Concat(pendiente.Keys).Distinct();
        var filas = personas.Select(id =>
            {
                var suyos = pagos.Where(p => p.CobradorId == id).ToList();
                var entregado = entregas.Where(e => e.CobradorId == id).ToList();
                var diferencia = entregado.Sum(e => e.DifferenceCents);
                return (Nombre: names.GetValueOrDefault(id) ?? "(persona sin descargar)", Recibos: suyos.Count, Cobrado: suyos.Sum(p => p.TotalCents),
                    Entregado: entregado.Sum(e => e.ReceivedCents), Diferencia: diferencia, Pendiente: pendiente.GetValueOrDefault(id));
            })
            .OrderByDescending(f => f.Cobrado)
            .ToList();

        return new Reporte("Cobranza por cobrador", periodo,
            [("Cobrado en el periodo", M(filas.Sum(f => f.Cobrado))), ("Entregado en el periodo", M(filas.Sum(f => f.Entregado))),
             ("Por entregar hoy", M(filas.Sum(f => f.Pendiente)))],
            [new ReporteTabla(null, ["PERSONA", "RECIBOS", "COBRADO", "ENTREGADO", "DIFERENCIA", "POR ENTREGAR"], [2.6f, 1, 1.3f, 1.3f, 1.3f, 1.4f],
                [false, true, true, true, true, true],
                filas.Select(f => new[] { f.Nombre, f.Recibos.ToString(CultureInfo.InvariantCulture), M(f.Cobrado), M(f.Entregado), f.Diferencia == 0 ? "—" : M(f.Diferencia), M(f.Pendiente) }).ToList(),
                ["Total", filas.Sum(f => f.Recibos).ToString(CultureInfo.InvariantCulture), M(filas.Sum(f => f.Cobrado)), M(filas.Sum(f => f.Entregado)),
                 M(filas.Sum(f => f.Diferencia)), M(filas.Sum(f => f.Pendiente))])],
            "Diferencia: lo que se contó al recibir menos lo que debía entregar (sus recibos menos sus gastos; negativo = faltó dinero). "
            + "Por entregar ya descuenta los gastos que registró cada cobrador.");
    }

    private static async Task<Reporte> AdeudosAsync(SinaguaDbContext db, CancellationToken ct)
    {
        var paid = await CobranzaDirectory.PaidFoliosAsync(db, ct);
        var pendientes = (await db.Set<LocalCargo>().AsNoTracking().Where(c => c.VoidedAt == null).ToListAsync(ct))
            .Where(c => !paid.ContainsKey(c.Id)).ToLookup(c => c.FamiliaId);
        var viviendas = await db.Viviendas.AsNoTracking().ToDictionaryAsync(v => v.Id, ct);
        var habitantes = await db.Habitantes.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        var filas = (await db.Familias.AsNoTracking().Where(f => f.IsActive).ToListAsync(ct))
            .Where(f => pendientes[f.Id].Any())
            .Select(f =>
            {
                var cargos = pendientes[f.Id].OrderBy(c => c.Year).ThenBy(c => c.Month).ToList();
                var titular = f.HeadId is { } h && habitantes.TryGetValue(h, out var n) ? n : f.Name;
                return (Titular: titular, Domicilio: viviendas.TryGetValue(f.ViviendaId, out var v) ? v.Label : "",
                    Periodos: cargos.Count(c => !c.IsMulta), Multas: cargos.Count(c => c.IsMulta),
                    Desde: Comunidad.Calendario.Label(cargos[0].Year, cargos[0].Month, cargos[0].Meses), Total: cargos.Sum(c => c.AmountCents));
            })
            .OrderByDescending(f => f.Total)
            .ToList();

        var hoy = DateOnly.FromDateTime(DateTime.Today);
        return new Reporte("Adeudos", $"al {hoy:dd/MM/yyyy}",
            [("Titulares que deben", filas.Count.ToString(CultureInfo.InvariantCulture)), ("Total por cobrar", M(filas.Sum(f => f.Total)))],
            [new ReporteTabla(null, ["TITULAR", "DOMICILIO", "PERIODOS", "MULTAS", "DESDE", "DEBE"], [2.4f, 2.6f, 1, 0.9f, 1.6f, 1.2f],
                [false, false, true, true, false, true],
                filas.Select(f => new[] { f.Titular, f.Domicilio, f.Periodos.ToString(CultureInfo.InvariantCulture), f.Multas.ToString(CultureInfo.InvariantCulture), f.Desde, M(f.Total) }).ToList(),
                ["Total", "", "", "", "", M(filas.Sum(f => f.Total))])]);
    }

    private static async Task<Reporte> GastosAsync(SinaguaDbContext db, DateOnly desde, DateOnly hasta, string periodo, CancellationToken ct)
    {
        var categorias = await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var gastos = (await db.Set<LocalGasto>().AsNoTracking().Where(g => g.VoidedAt == null).ToListAsync(ct))
            .Where(g => InRange(g.SpentOn, desde, hasta)).OrderBy(g => g.SpentOn, StringComparer.Ordinal).ToList();
        var sinComprobante = gastos.Count(g => !g.TieneComprobante);
        return new Reporte("Gastos", periodo,
            [("Gastos", gastos.Count.ToString(CultureInfo.InvariantCulture)), ("Total gastado", M(gastos.Sum(g => g.AmountCents))),
             ("Sin comprobante", sinComprobante.ToString(CultureInfo.InvariantCulture))],
            [new ReporteTabla(null, ["FECHA", "CONCEPTO", "FONDO", "COMPROBANTE", "IMPORTE"], [1.1f, 3, 2, 1.2f, 1.2f], [false, false, false, false, true],
                gastos.Select(g => new[] { GastosDirectory.DateLabel(g.SpentOn), g.Concepto,
                    g.FondoId is { } f ? categorias.GetValueOrDefault(f) ?? "" : GastosDirectory.CuotasFondo,
                    g.TieneComprobante ? "Sí" : "Falta", M(g.AmountCents) }).ToList(),
                ["Total", "", "", "", M(gastos.Sum(g => g.AmountCents))])]);
    }

    private static async Task<Reporte> IngresosAsync(SinaguaDbContext db, DateOnly desde, DateOnly hasta, string periodo, CancellationToken ct)
    {
        var categorias = await db.Set<LocalCategoriaIngreso>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var ingresos = (await db.Set<LocalIngreso>().AsNoTracking().Where(i => i.VoidedAt == null).ToListAsync(ct))
            .Where(i => InRange(i.ReceivedOn, desde, hasta)).OrderBy(i => i.ReceivedOn, StringComparer.Ordinal).ToList();
        return new Reporte("Ingresos extras", periodo,
            [.. ingresos.GroupBy(i => i.CategoriaId).OrderBy(g => categorias.GetValueOrDefault(g.Key))
                .Select(g => (categorias.GetValueOrDefault(g.Key) ?? "(categoría sin descargar)", M(g.Sum(i => i.AmountCents)))),
             ("Total", M(ingresos.Sum(i => i.AmountCents)))],
            [new ReporteTabla(null, ["FECHA", "CATEGORÍA", "NOTA", "IMPORTE"], [1.1f, 2.2f, 3, 1.2f], [false, false, false, true],
                ingresos.Select(i => new[] { IngresosDirectory.DateLabel(i.ReceivedOn), categorias.GetValueOrDefault(i.CategoriaId) ?? "", i.Note ?? "", M(i.AmountCents) }).ToList(),
                ["Total", "", "", M(ingresos.Sum(i => i.AmountCents))])]);
    }
}
