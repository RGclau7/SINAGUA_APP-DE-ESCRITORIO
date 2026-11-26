using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Al cerrar la sesión, sus pantallas dejan de recargarse con cada sincronización.</summary>
public class CerrarSesionTests
{
    private sealed class Pantalla : ViewModelBase
    {
        public int Recargas { get; private set; }

        public Pantalla(SyncService sync) => ReloadOnSync(sync, () =>
        {
            Recargas++;
            return Task.CompletedTask;
        });
    }

    [AvaloniaFact]
    public async Task Closed_screens_stop_reloading_after_sync()
    {
        using var db = new TestDb();
        var sync = new SyncService(db, new FakeApi(), []);
        var pantalla = new Pantalla(sync);

        await sync.RunOnceAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, pantalla.Recargas);

        pantalla.Dispose();
        await sync.RunOnceAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, pantalla.Recargas);
    }
}
