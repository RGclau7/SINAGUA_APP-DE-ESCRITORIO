using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Barra de estado: en línea / sin conexión, cambios pendientes y última sincronización.</summary>
public partial class ConnectionStatusViewModel : ViewModelBase
{
    private readonly ConnectivityMonitor _connectivity;
    private readonly SyncService _sync;
    private readonly SyncScheduler _scheduler;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _isOnline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingText))]
    private int _pendingCount;

    [ObservableProperty]
    private string _syncMessage = "Aún no se han enviado cambios en esta sesión.";

    public ConnectionStatusViewModel(ConnectivityMonitor connectivity, SyncService sync, SyncScheduler scheduler)
    {
        _connectivity = connectivity;
        _sync = sync;
        _scheduler = scheduler;

        _isOnline = connectivity.IsOnline;
        _connectivity.StatusChanged += (_, online) => Dispatcher.UIThread.Post(() => IsOnline = online);
        _sync.Completed += (_, report) => Dispatcher.UIThread.Post(() => _ = OnSyncCompletedAsync(report));
        _ = RefreshPendingAsync();
    }

    public string StatusText => IsOnline ? "En línea" : "Sin conexión";

    public string PendingText => PendingCount switch
    {
        0 => "Todo al día",
        1 => "1 cambio pendiente",
        _ => $"{PendingCount} cambios pendientes",
    };

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        SyncMessage = "Sincronizando…";
        if (!await _connectivity.CheckNowAsync())
        {
            SyncMessage = "Sin conexión; los cambios siguen guardados en este equipo.";
            return;
        }

        await _scheduler.SyncNowAsync();
    }

    private async Task OnSyncCompletedAsync(SyncReport report)
    {
        SyncMessage = report.State switch
        {
            SyncState.Idle when report.Message is not null => report.Message,
            SyncState.Idle => FriendlySync(report),
            _ => report.Message ?? report.State.ToString(),
        };
        await RefreshPendingAsync();
    }

    private static string FriendlySync(SyncReport report)
    {
        var text = $"Todo al día · última revisión a las {DateTime.Now:HH:mm}";
        if (report.Pushed > 0)
        {
            text += report.Pushed == 1 ? " · se envió 1 cambio" : $" · se enviaron {report.Pushed} cambios";
        }
        if (report.Rejected > 0)
        {
            text += report.Rejected == 1 ? " · 1 cambio no se aceptó (revísalo en su pantalla)" : $" · {report.Rejected} cambios no se aceptaron (revísalos en su pantalla)";
        }

        return text;
    }

    /// <summary>Actualiza el contador de cambios pendientes (llamar tras guardar algo localmente).</summary>
    public async Task RefreshPendingAsync() => PendingCount = await _sync.PendingCountAsync();
}
