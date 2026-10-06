using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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

/// <summary>Menú lateral que se oculta (solo íconos) y preferencias por equipo.</summary>
public sealed class SidebarTests : IDisposable
{
    private readonly string _prefsPath = Path.Combine(Path.GetTempPath(), $"sinagua-prefs-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_prefsPath);

    private async Task<(MainWindow Window, ShellViewModel Shell, TestDb Db)> LoggedInAsync(double width)
    {
        var db = new TestDb();
        var api = new FakeApi();
        api.AddUser("admin@sanisidro.test", "prueba12345");
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var prefs = new PreferencesStore(_prefsPath);
        var vm = new MainViewModel(connection, auth, new UserDirectory(db), sync, new ThemeViewModel(prefs), prefs, api, new AuditQuery(db), new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts()), new Sinagua.Core.Cuotas.CuotasDirectory(db), new Sinagua.Core.Movements.MovementVoider(db), new Sinagua.Core.Cobradores.AsignacionesDirectory(db), new Sinagua.Core.Cobranza.CobranzaDirectory(db, new Sinagua.Core.Data.FolioService(db)));
        var window = new MainWindow(auth) { DataContext = vm, Width = width, Height = 768 };
        window.Show();

        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = "admin@sanisidro.test";
        login.Password = "prueba12345";
        await login.LoginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        return (window, Assert.IsType<ShellViewModel>(vm.CurrentPage), db);
    }

    private PreferencesStore.Preferences SavedPrefs()
        => JsonSerializer.Deserialize<PreferencesStore.Preferences>(File.ReadAllText(_prefsPath))!;

    [AvaloniaFact]
    public async Task Toggle_collapses_to_icons_and_is_remembered()
    {
        var (_, shell, db) = await LoggedInAsync(1366);
        using var _db = db;

        Assert.False(shell.IsSidebarCollapsed);
        Assert.Equal(248, shell.SidebarWidth);
        Assert.Equal("Ocultar menú", shell.SidebarToggleTip);

        shell.ToggleSidebarCommand.Execute(null);

        Assert.True(shell.IsSidebarCollapsed);
        Assert.Equal(72, shell.SidebarWidth);
        Assert.Equal("Mostrar menú", shell.SidebarToggleTip);
        Assert.True(SavedPrefs().SidebarCollapsed);

        // Al volver a entrar (otra ventana, mismas preferencias) sigue compacto.
        var (_, again, db2) = await LoggedInAsync(1366);
        using var _db2 = db2;
        Assert.True(again.IsSidebarCollapsed);
    }

    [AvaloniaFact]
    public async Task Narrow_window_starts_compact_unless_user_chose()
    {
        var (_, narrow, db) = await LoggedInAsync(1024);
        using var _db = db;
        Assert.True(narrow.IsSidebarCollapsed);

        narrow.ToggleSidebarCommand.Execute(null); // elige verlo completo
        var (_, again, db2) = await LoggedInAsync(1024);
        using var _db2 = db2;
        Assert.False(again.IsSidebarCollapsed);
    }

    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.Meta)]
    public async Task Ctrl_or_cmd_B_toggles_menu(RawInputModifiers modifier)
    {
        var (window, shell, db) = await LoggedInAsync(1366);
        using var _db = db;

        window.KeyPressQwerty(PhysicalKey.B, modifier);
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.IsSidebarCollapsed);

        window.KeyPressQwerty(PhysicalKey.B, modifier);
        Dispatcher.UIThread.RunJobs();
        Assert.False(shell.IsSidebarCollapsed);
    }

    [AvaloniaFact]
    public void Theme_defaults_to_light_and_old_system_choice_becomes_light()
    {
        Assert.Equal(ThemeMode.Light, new ThemeViewModel(new PreferencesStore(_prefsPath)).Mode);

        File.WriteAllText(_prefsPath, """{"Theme":"System"}""");
        Assert.Equal(ThemeMode.Light, new ThemeViewModel(new PreferencesStore(_prefsPath)).Mode);

        var theme = new ThemeViewModel(new PreferencesStore(_prefsPath));
        theme.IsDark = true;
        Assert.Equal("Dark", SavedPrefs().Theme);
        Assert.Equal(ThemeMode.Dark, new ThemeViewModel(new PreferencesStore(_prefsPath)).Mode);
        theme.IsLight = true;
    }
}
