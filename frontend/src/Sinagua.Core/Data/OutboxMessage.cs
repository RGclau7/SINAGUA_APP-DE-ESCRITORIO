namespace Sinagua.Core.Data;

public enum SyncOp
{
    Create,
    Update,
    Delete,

    /// <summary>Anulación de un movimiento con motivo (no lo borra).</summary>
    Void,
}

public enum OutboxStatus
{
    /// <summary>Aún no confirmada por el servidor.</summary>
    Pending,

    /// <summary>El servidor la aceptó.</summary>
    Accepted,

    /// <summary>El servidor la rechazó (regla de negocio o conflicto); se avisa al usuario.</summary>
    Rejected,
}

/// <summary>
/// Cola de salida: cada escritura local deja aquí una mutación en la misma transacción.
/// Su <see cref="Id"/> es el mutation_id, lo que hace idempotente el reenvío.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long Sequence { get; set; }

    public required string Entity { get; set; }

    public Guid EntityId { get; set; }

    public SyncOp Op { get; set; }

    public required string PayloadJson { get; set; }

    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public string? RejectionCode { get; set; }

    public string? RejectionMessage { get; set; }

    /// <summary>Avisos del servidor al aceptar la mutación (ej. reasignar viviendas).</summary>
    public string? ServerNotices { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }
}
