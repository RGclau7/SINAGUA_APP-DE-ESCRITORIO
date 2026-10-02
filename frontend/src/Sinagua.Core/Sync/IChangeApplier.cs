using Sinagua.Core.Api;
using Sinagua.Core.Data;

namespace Sinagua.Core.Sync;

/// <summary>
/// Aplica en SQLite un cambio que viene del servidor. Cada módulo de negocio (M4 en adelante)
/// registra el suyo. En catálogos el servidor manda: el applier sobrescribe la copia local.
/// </summary>
public interface IChangeApplier
{
    string Entity { get; }

    Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct);

    /// <summary>
    /// Borra la copia local cuando el usuario actual ya no puede ver esta entidad
    /// (por ejemplo, en el equipo entra un cobrador después de un administrador).
    /// </summary>
    Task ClearAsync(SinaguaDbContext db, CancellationToken ct) => Task.CompletedTask;
}
