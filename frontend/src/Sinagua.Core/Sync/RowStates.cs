using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;

namespace Sinagua.Core.Sync;

/// <summary>Estado de envío de cada registro de una entidad: solo en el equipo, rechazado o ya en el servidor.</summary>
public static class RowStates
{
    public const string PendingMessage = "Guardado en este equipo; se enviará cuando haya internet.";

    public static async Task<Dictionary<Guid, (RowState State, string? Message)>> ForAsync(SinaguaDbContext db, string entity, CancellationToken ct)
        => (await db.Outbox.AsNoTracking().Where(o => o.Entity == entity).ToListAsync(ct))
            .GroupBy(o => o.EntityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First() switch
            {
                { Status: OutboxStatus.Pending } => (RowState.Pending, PendingMessage),
                { Status: OutboxStatus.Rejected } m => (RowState.Rejected, m.RejectionMessage),
                _ => (RowState.Synced, (string?)null),
            });
}

/// <summary>Algo que se hace después de cada sincronización con internet (p. ej. subir comprobantes).</summary>
public interface IAfterSyncStep
{
    Task RunAsync(Guid deviceId, CancellationToken ct);
}
