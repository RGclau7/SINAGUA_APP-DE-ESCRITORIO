using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Data;
using Sinagua.Core.Entregas;
using Sinagua.Core.Gastos;
using Sinagua.Core.Padron;

namespace Sinagua.Core.Alertas;

public enum AlertaNivel
{
    /// <summary>Hay que revisarlo ya (falta dinero, un fondo en negativo…).</summary>
    Grave,

    /// <summary>Conviene atenderlo (comprobante faltante, dinero sin entregar…).</summary>
    Aviso,
}

/// <summary>Pantalla donde se atiende la alerta.</summary>
public enum AlertaDestino
{
    Entregas,
    Gastos,
    Sincronizacion,
}

public record Alerta(AlertaNivel Nivel, string Titulo, string Detalle, DateTimeOffset Fecha, AlertaDestino Destino);

/// <summary>
/// Alertas (M11), calculadas en el equipo con lo sincronizado, también sin conexión: diferencias
/// en las entregas, recibos anulados que ya se habían entregado, fondos en negativo, gastos sin
/// comprobante, dinero que lleva días sin entregarse y cambios que el servidor no aceptó.
/// </summary>
public class AlertasDirectory(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    /// <summary>Días que puede tener un cobrador el dinero antes de avisar.</summary>
    public const int DiasSinEntregar = 7;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<IReadOnlyList<Alerta>> ListAsync(UserSession session, CancellationToken ct = default)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador ve las alertas.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var names = await EntregasDirectory.NamesAsync(db, ct);
        string Name(Guid id, string? fallback = null) => names.GetValueOrDefault(id) ?? fallback ?? "un cobrador";
        var now = _time.GetUtcNow();
        var alertas = new List<Alerta>();

        // Entregas: diferencias y recibos anulados después de entregarse.
        var entregas = await db.Set<LocalEntrega>().AsNoTracking().Where(e => e.VoidedAt == null).ToListAsync(ct);
        var pagos = await db.Set<LocalPago>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var gastos = await db.Set<LocalGasto>().AsNoTracking().ToDictionaryAsync(g => g.Id, ct);
        foreach (var e in entregas)
        {
            if (e.DifferenceCents != 0)
            {
                var texto = e.DifferenceCents < 0 ? $"Faltaron {PadronDirectory.Money(-e.DifferenceCents)}" : $"Sobraron {PadronDirectory.Money(e.DifferenceCents)}";
                alertas.Add(new Alerta(AlertaNivel.Grave, $"{texto} en la entrega de {Name(e.CobradorId)}",
                    $"Se esperaban {PadronDirectory.Money(e.CashExpectedCents)}"
                    + (e.GastosCents > 0 ? $" (ya descontados {PadronDirectory.Money(e.GastosCents)} de gastos)" : "")
                    + $" y se recibieron {PadronDirectory.Money(e.ReceivedCents)}."
                    + (e.Note is { } n ? $" Nota: «{n}»." : ""), e.ReceivedAt, AlertaDestino.Entregas));
            }
            foreach (var g in e.GastoIds.Where(gastos.ContainsKey).Select(id => gastos[id]).Where(g => g.IsVoided))
            {
                alertas.Add(new Alerta(AlertaNivel.Grave, $"Se anuló el gasto «{g.Concepto}» que ya se había descontado",
                    $"Se descontó {PadronDirectory.Money(g.AmountCents)} en la entrega de {Name(e.CobradorId)} del {e.ReceivedAt.ToLocalTime():dd/MM/yyyy}; ese dinero lo debe el cobrador."
                    + (g.VoidReason is { } r ? $" Motivo: «{r}»." : ""), g.VoidedAt ?? e.ReceivedAt, AlertaDestino.Entregas));
            }
            foreach (var id in e.PagoIds.Where(id => pagos.TryGetValue(id, out var p) && p.IsVoided))
            {
                var p = pagos[id];
                alertas.Add(new Alerta(AlertaNivel.Grave, $"Se anuló el recibo {p.Folio} que ya se había entregado",
                    $"Estaba en la entrega de {Name(e.CobradorId)} del {e.ReceivedAt.ToLocalTime():dd/MM/yyyy}; ese dinero ya no corresponde a un cobro."
                    + (p.VoidReason is { } r ? $" Motivo: «{r}»." : ""), p.VoidedAt ?? e.ReceivedAt, AlertaDestino.Entregas));
            }
        }

        // Dinero que lleva días sin entregarse.
        foreach (var g in (await EntregasDirectory.PorEntregarAsync(db, ct)).GroupBy(p => p.CobradorId))
        {
            var desde = g.Min(p => p.PaidAt);
            var dias = (int)(now - desde).TotalDays;
            if (dias >= DiasSinEntregar)
            {
                alertas.Add(new Alerta(AlertaNivel.Aviso, $"{Name(g.Key, g.First().CobradorName)} tiene {PadronDirectory.Money(g.Sum(p => p.TotalCents))} sin entregar",
                    $"{g.Count()} recibo(s); el más antiguo es de hace {dias} días.", desde, AlertaDestino.Entregas));
            }
        }

        // Fondos en negativo.
        foreach (var f in (await GastosDirectory.FondosAsync(db, ct)).Where(f => f.SaldoCents < 0))
        {
            alertas.Add(new Alerta(AlertaNivel.Grave, $"El fondo {f.Name} está en negativo",
                $"Salió {PadronDirectory.Money(f.SalidasCents)} y solo entró {PadronDirectory.Money(f.EntradasCents)}.", now, AlertaDestino.Gastos));
        }

        // Gastos sin comprobante.
        foreach (var g in await db.Set<LocalGasto>().AsNoTracking().Where(g => g.VoidedAt == null && !g.HasComprobante && g.ComprobantePath == null).ToListAsync(ct))
        {
            alertas.Add(new Alerta(AlertaNivel.Aviso, $"Gasto sin comprobante: {g.Concepto}",
                $"{PadronDirectory.Money(g.AmountCents)} del {GastosDirectory.DateLabel(g.SpentOn)}. Adjunte la foto o el PDF del ticket o factura.",
                g.CreatedAt, AlertaDestino.Gastos));
        }

        // Cambios que el servidor no aceptó en los últimos 30 días.
        // Un rechazo ya corregido (después se aceptó otro cambio del mismo registro) no se cuenta.
        var outbox = await db.Outbox.AsNoTracking().Where(o => o.Status == OutboxStatus.Rejected || o.Status == OutboxStatus.Accepted).ToListAsync(ct);
        var corregidos = outbox.Where(o => o.Status == OutboxStatus.Accepted)
            .GroupBy(o => (o.Entity, o.EntityId)).ToDictionary(g => g.Key, g => g.Max(o => o.Sequence));
        var rechazados = outbox.Where(o => o.Status == OutboxStatus.Rejected)
            .Where(o => !(corregidos.TryGetValue((o.Entity, o.EntityId), out var ultimo) && ultimo > o.Sequence))
            .Where(o => (o.ProcessedAt ?? o.OccurredAt) > now.AddDays(-30))
            .OrderByDescending(o => o.Sequence)
            .ToList();
        if (rechazados.Count > 0)
        {
            alertas.Add(new Alerta(AlertaNivel.Grave,
                rechazados.Count == 1 ? "Un cambio no se guardó en el servidor" : $"{rechazados.Count} cambios no se guardaron en el servidor",
                $"Motivo: «{rechazados[0].RejectionMessage ?? "sin motivo"}». Ese cambio solo quedó en este equipo. Abra la pantalla donde lo hizo (aparece como «No aceptado»), corrija lo que dice el motivo y vuelva a guardar.",
                rechazados[0].ProcessedAt ?? rechazados[0].OccurredAt, AlertaDestino.Sincronizacion));
        }

        return alertas.OrderBy(a => a.Nivel).ThenByDescending(a => a.Fecha).ToList();
    }
}
