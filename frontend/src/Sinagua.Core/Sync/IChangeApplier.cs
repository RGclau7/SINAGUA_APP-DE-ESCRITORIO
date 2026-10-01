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
}
