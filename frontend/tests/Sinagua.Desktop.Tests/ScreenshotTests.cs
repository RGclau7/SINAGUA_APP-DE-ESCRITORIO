using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>
/// Capturas del diseño a 1366x768 en tema claro y oscuro (docs/capturas). Solo guarda
/// imágenes si se define SINAGUA_SNAPSHOTS; además verifica que el tema se aplica.
/// </summary>
public class ScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Login_menu_and_users_in_both_themes(ThemeMode mode, string suffix)
    {
        using var db = new TestDb();
        var api = new FakeApi();
        api.AddUser("lupita@sanisidro.mx", "clave-correcta");
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, [new UsersChangeApplier()]);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var directory = new UserDirectory(db);
        var theme = new ThemeViewModel(PreferencesStore.InMemory());
        var vm = new MainViewModel(connection, auth, directory, sync, theme, PreferencesStore.InMemory());
        var window = new MainWindow(auth) { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();

        theme.SetModeCommand.Execute(mode);
        Assert.Equal(mode == ThemeMode.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light,
            Avalonia.Application.Current!.ActualThemeVariant);

        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = "lupita@sanisidro.mx";
        Save(window, $"login-{suffix}");

        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        await connection.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var shell = Assert.IsType<ShellViewModel>(vm.CurrentPage);
        Save(window, $"menu-{suffix}");

        var session = shell.Session;
        await directory.CreateAsync(session, "Juan Pérez Gómez", "juan@sanisidro.mx", "cobrador", "clave-segura-123");
        await directory.CreateAsync(session, "María López", "maria@sanisidro.mx", "administrador", "clave-segura-123");
        var rosa = (await directory.CreateAsync(session, "Rosa Hernández", "rosa@sanisidro.mx", "cobrador", "clave-segura-123")).User!;
        await directory.SetActiveAsync(session, rosa.Id, false);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.UsersKey);
        var users = Assert.IsType<UsersViewModel>(shell.CurrentContent);
        await users.RefreshAsync();
        users.Selected = users.Rows.First();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"usuarios-{suffix}");

        shell.ToggleSidebarCommand.Execute(null);
        await Task.Delay(300); // la animación del ancho
        Save(window, $"menu-compacto-{suffix}");

        theme.SetModeCommand.Execute(ThemeMode.Light);
    }

    private static void Save(Window window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (dir is null)
        {
            return;
        }

        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }
}
