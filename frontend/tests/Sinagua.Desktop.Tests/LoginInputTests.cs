using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>Inicio de sesión escribiendo con el teclado en los campos reales, como un usuario.</summary>
public class LoginInputTests
{
    [AvaloniaFact]
    public async Task Typing_credentials_and_pressing_enter_logs_in()
    {
        using var db = new TestDb();
        var api = new FakeApi();
        api.AddUser("admin@sanisidro.test", "prueba12345");
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var vm = new MainViewModel(connection, auth, new UserDirectory(db), sync, new ThemeViewModel(PreferencesStore.InMemory()), PreferencesStore.InMemory(), api, new AuditQuery(db), new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts()), new Sinagua.Core.Cuotas.CuotasDirectory(db), new Sinagua.Core.Movements.MovementVoider(db), new Sinagua.Core.Cobradores.AsignacionesDirectory(db), new Sinagua.Core.Cobranza.CobranzaDirectory(db, new Sinagua.Core.Data.FolioService(db)));
        var window = new MainWindow(auth) { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var boxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
        Assert.Equal(2, boxes.Count);

        boxes[0].Focus();
        window.KeyTextInput("admin@sanisidro.test");
        boxes[1].Focus();
        window.KeyTextInput("prueba12345");
        Dispatcher.UIThread.RunJobs();

        var login = (LoginViewModel)vm.CurrentPage;
        Assert.Equal("admin@sanisidro.test", login.Email);
        Assert.Equal("prueba12345", login.Password);
        Assert.True(login.LoginCommand.CanExecute(null));

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        for (var i = 0; i < 20 && vm.CurrentPage is LoginViewModel; i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(vm.CurrentPage is ShellViewModel, (vm.CurrentPage as LoginViewModel)?.ErrorMessage ?? "Sigue en el login");
    }
}
