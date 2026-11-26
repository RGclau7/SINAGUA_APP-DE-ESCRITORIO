using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public abstract class ViewModelBase : ObservableObject, IDisposable
{
    private readonly List<Action> _cleanup = [];
    private bool _disposed;

    /// <summary>
    /// Vuelve a cargar la pantalla cada vez que termina una sincronización. La suscripción se quita
    /// al cerrar la sesión (Dispose): así las pantallas de una sesión vieja no siguen trabajando.
    /// </summary>
    protected void ReloadOnSync(SyncService sync, Func<Task> reload)
    {
        EventHandler<SyncReport> handler = (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                _ = reload();
            }
        });
        sync.Completed += handler;
        _cleanup.Add(() => sync.Completed -= handler);
    }

    /// <summary>Algo que hay que deshacer al cerrar la pantalla.</summary>
    protected void OnDispose(Action cleanup) => _cleanup.Add(cleanup);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var cleanup in _cleanup)
        {
            cleanup();
        }

        _cleanup.Clear();
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }
}
