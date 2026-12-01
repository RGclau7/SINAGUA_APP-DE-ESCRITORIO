using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>Bitácora de superadministradores: lista, filtro por persona y «Ver más».</summary>
public class SuperBitacoraTests
{
    private static readonly Guid Claudia = Guid.NewGuid();
    private static readonly Guid Jordan = Guid.NewGuid();

    private static FakeApi Api(int extra = 0)
    {
        var api = new FakeApi();
        api.SuperAdmins.Add(new SuperAdminInfo(Claudia, "Claudia Ramírez", "claudia@sinagua.mx", "active", true));
        api.SuperAdmins.Add(new SuperAdminInfo(Jordan, "Jordan Cázares", "jordan@sinagua.mx", "active", false));
        var t = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.FromHours(-6));
        api.SuperBitacora.Add(new SuperBitacoraEntry(1, t, "auth.login", "Inició sesión", Claudia, "Claudia Ramírez", null, null));
        api.SuperBitacora.Add(new SuperBitacoraEntry(2, t.AddMinutes(5), "user.invited", "Dio de alta a una persona por correo", Claudia, "Claudia Ramírez", null, "Jordan Cázares (jordan@sinagua.mx) · como superadministrador"));
        api.SuperBitacora.Add(new SuperBitacoraEntry(3, t.AddMinutes(30), "community.deactivated", "Desactivó la comunidad", Jordan, "Jordan Cázares", "El Salto", "motivo: No pagó el servicio"));
        for (var i = 0; i < extra; i++)
        {
            api.SuperBitacora.Add(new SuperBitacoraEntry(100 + i, t.AddDays(1), "auth.login", "Inició sesión", Jordan, "Jordan Cázares", null, null));
        }
        return api;
    }

    [AvaloniaFact]
    public async Task Shows_newest_first_filters_by_person_and_loads_more()
    {
        var vm = new SuperBitacoraViewModel(Api());
        await vm.RefreshAsync();
        Assert.Equal(3, vm.Rows.Count);
        var primero = vm.Rows[0];
        Assert.Equal("Jordan Cázares", primero.Who);
        Assert.Equal("Desactivó la comunidad", primero.What);
        Assert.Equal("Comunidad: El Salto · motivo: No pagó el servicio", primero.Detail);
        Assert.False(vm.HasMore);

        await Task.Delay(50);
        Assert.Equal(["Todos", "Claudia Ramírez", "Jordan Cázares"], vm.Filtros.Select(f => f.Name));
        vm.Filtro = vm.Filtros.Single(f => f.Id == Claudia);
        await vm.RefreshAsync();
        Assert.Equal(2, vm.Rows.Count);
        Assert.All(vm.Rows, r => Assert.Equal("Claudia Ramírez", r.Who));

        vm.Filtro = vm.Filtros[0];
        await vm.RefreshAsync();
        vm.IsTabComunidades = true;
        Assert.Equal("Desactivó la comunidad", Assert.Single(vm.Rows).What);
        vm.IsTabTodo = true;
        vm.Search = "jordan@sinagua";
        Assert.Equal("user.invited", Assert.Single(vm.Rows).Entry.Action);
        vm.Search = "";

        var mucho = new SuperBitacoraViewModel(Api(extra: 40));
        await mucho.RefreshAsync();
        Assert.Equal(30, mucho.Rows.Count);
        Assert.True(mucho.HasMore);
        await mucho.MoreCommand.ExecuteAsync(null);
        Assert.Equal(43, mucho.Rows.Count);
        Assert.False(mucho.HasMore);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Page_renders(ThemeMode mode, string suffix)
    {
        new ThemeViewModel(PreferencesStore.InMemory()).SetModeCommand.Execute(mode);
        var vm = new SuperBitacoraViewModel(Api());
        await vm.RefreshAsync();
        var window = new Window { Width = 1100, Height = 520, Content = new SuperBitacoraView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.Equal(3, vm.Rows.Count);
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
        {
            Directory.CreateDirectory(dir);
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"super-bitacora-{suffix}.png"));
        }
    }
}
