namespace Sinagua.Core.Padron;

/// <summary>
/// Adeudo de una familia o vivienda, en centavos, para advertir antes de darla de baja (CDU5).
/// Lo calculará Cobranza (M7) con los cargos y pagos guardados en el equipo; mientras tanto
/// nadie debe nada.
/// </summary>
public interface IDebtLookup
{
    Task<long> OwedByFamiliaAsync(Guid familiaId, CancellationToken ct = default);

    Task<long> OwedByViviendaAsync(Guid viviendaId, CancellationToken ct = default);
}

public class NoDebts : IDebtLookup
{
    public Task<long> OwedByFamiliaAsync(Guid familiaId, CancellationToken ct = default) => Task.FromResult(0L);

    public Task<long> OwedByViviendaAsync(Guid viviendaId, CancellationToken ct = default) => Task.FromResult(0L);
}
