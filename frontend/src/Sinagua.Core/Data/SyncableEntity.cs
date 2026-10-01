namespace Sinagua.Core.Data;

/// <summary>
/// Base de todo registro que se sincroniza con el servidor. El UUID se genera en el
/// equipo al crear el registro, así nunca choca con los de otros equipos aunque no haya red.
/// </summary>
public abstract class SyncableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Nombre de la entidad en el contrato de /api/v1/sync (ej. "pagos").</summary>
    public abstract string SyncEntityName { get; }
}
