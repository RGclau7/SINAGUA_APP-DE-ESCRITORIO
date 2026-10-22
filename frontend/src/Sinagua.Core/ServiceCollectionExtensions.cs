using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Entregas;
using Sinagua.Core.Gastos;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Registra la base local, la sincronización y el monitor de conexión.</summary>
    public static IServiceCollection AddSinaguaCore(this IServiceCollection services, string databasePath)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();

        services.AddDbContextFactory<SinaguaDbContext>(o => o.UseSqlite(connectionString));
        services.AddSingleton<ITokenStore, InMemoryTokenStore>();
        services.AddSingleton<FolioService>();
        services.AddSingleton<ConnectivityMonitor>();
        services.AddSingleton<SyncService>();
        services.AddSingleton<SyncScheduler>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new AuthOptions());
        services.AddSingleton<AuthService>();
        services.AddSingleton<UserDirectory>();
        services.AddSingleton<IChangeApplier, UsersChangeApplier>();
        services.AddSingleton<IChangeApplier, AuditChangeApplier>();
        services.AddSingleton<AuditQuery>();
        services.AddSingleton<IDebtLookup, CargoDebts>();
        services.AddSingleton<CuotasDirectory>();
        services.AddSingleton<AsignacionesDirectory>();
        services.AddSingleton<CobranzaDirectory>();
        services.AddSingleton<AjustesDirectory>();
        services.AddSingleton<IChangeApplier, AjustesChangeApplier>();
        services.AddSingleton<IChangeApplier, PagosChangeApplier>();
        services.AddSingleton<IChangeApplier, AsignacionesChangeApplier>();
        services.AddSingleton<IChangeApplier, CuotasChangeApplier>();
        services.AddSingleton<IChangeApplier, PeriodosChangeApplier>();
        services.AddSingleton<IChangeApplier, CargosChangeApplier>();
        services.AddSingleton<PadronDirectory>();
        services.AddSingleton<IChangeApplier, ViviendasChangeApplier>();
        services.AddSingleton<IChangeApplier, FamiliasChangeApplier>();
        services.AddSingleton<IChangeApplier, HabitantesChangeApplier>();
        services.AddSingleton<IngresosDirectory>();
        services.AddSingleton<IChangeApplier, CategoriasIngresoChangeApplier>();
        services.AddSingleton<IChangeApplier, IngresosChangeApplier>();
        services.AddSingleton(new ComprobanteStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".", "comprobantes")));
        services.AddSingleton<GastosDirectory>();
        services.AddSingleton<IChangeApplier, GastosChangeApplier>();
        services.AddSingleton<IAfterSyncStep, ComprobanteUploader>();
        services.AddSingleton<EntregasDirectory>();
        services.AddSingleton<IChangeApplier, EntregasChangeApplier>();
        services.AddSingleton<Alertas.AlertasDirectory>();
        services.AddSingleton<Reportes.ReportesDirectory>();
        services.AddSingleton<MovementVoider>();

        return services;
    }
}
