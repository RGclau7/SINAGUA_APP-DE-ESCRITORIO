using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>Superadministrador: lista de superadministradores y alta de otro con su PIN de seguridad.</summary>
public class SuperAdminsTests
{
    private static FakeApi Api()
    {
        var api = new FakeApi();
        api.SuperAdmins.Add(new SuperAdminInfo(Guid.NewGuid(), "Claudia Ramírez", "claudia@sinagua.mx", "active", true));
        return api;
    }

    [AvaloniaFact]
    public async Task Lists_superadmins_and_invites_one_with_the_security_pin()
    {
        var api = Api();
        var vm = new SuperAdminsViewModel(api);
        await vm.RefreshAsync();
        var me = Assert.Single(vm.Rows);
        Assert.Equal("Claudia Ramírez (usted)", me.Name);
        Assert.Equal("Activo", me.EstadoLabel);
        Assert.Equal("1 superadministrador", vm.ListStatus);

        // Sin PIN de seguridad: dice dónde crearlo.
        vm.NewCommand.Execute(null);
        vm.FormName = "Jordan Cázares";
        vm.FormEmail = "Jordan@Sinagua.mx";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal("Primero cree su PIN de seguridad: en Comunidades, botón «Mi PIN».", vm.Error);
        Assert.True(vm.IsFormOpen);

        // PIN equivocado: se borra el PIN y no se da de alta.
        api.SecurityPin = "482913";
        vm.FormPin = "111111";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.StartsWith("El PIN no es correcto", vm.Error);
        Assert.Equal("", vm.FormPin);
        Assert.Single(api.SuperAdmins);

        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.False(vm.IsFormOpen);
        Assert.Null(vm.Error);
        Assert.Contains("jordan@sinagua.mx", vm.Notice);
        Assert.Equal(2, vm.Rows.Count);
        var nuevo = vm.Rows.Single(r => r.Email == "jordan@sinagua.mx");
        Assert.Equal("Falta activar", nuevo.EstadoLabel);
        Assert.Equal("2 superadministradores", vm.ListStatus);
    }

    [AvaloniaFact]
    public async Task Edits_own_data_and_another_superadmin_with_the_pin()
    {
        var api = Api();
        var otro = new SuperAdminInfo(Guid.NewGuid(), "Jordan", "jordan@sinagua.mx", "active", false);
        api.SuperAdmins.Add(otro);
        api.SecurityPin = "482913";
        var vm = new SuperAdminsViewModel(api);
        await vm.RefreshAsync();

        // Clic en su propia fila: sus datos.
        vm.SelectedRow = vm.Rows.Single(r => r.Info.IsMe);
        Assert.True(vm.IsFormOpen);
        Assert.Equal("Mis datos", vm.FormTitle);
        Assert.Equal("Guardar cambios", vm.SendLabel);
        Assert.Null(vm.SelectedRow);
        vm.FormName = "Claudia Abigail Ramírez";
        vm.FormPhone = "(415) 111-2233";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.False(vm.IsFormOpen);
        Assert.Equal("Sus datos quedaron guardados.", vm.Notice);
        var yo = vm.Rows.Single(r => r.Info.IsMe);
        Assert.Equal("Claudia Abigail Ramírez (usted)", yo.Name);
        Assert.Equal("415 111 2233", yo.Phone);

        // Los de otro superadministrador; un teléfono incompleto no se manda.
        vm.Edit(vm.Rows.Single(r => r.Email == "jordan@sinagua.mx").Info);
        Assert.Equal("Datos de Jordan", vm.FormTitle);
        vm.FormName = "Jordan Cázares Elías";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal("Los datos de Jordan Cázares Elías quedaron guardados.", vm.Notice);
        Assert.Contains(vm.Rows, r => r.Name == "Jordan Cázares Elías");
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Page_renders_list_and_form(ThemeMode mode, string suffix)
    {
        var api = Api();
        api.SuperAdmins.Add(new SuperAdminInfo(Guid.NewGuid(), "Jordan Cázares", "jordan@sinagua.mx", "pending", false));
        new ThemeViewModel(Sinagua.Desktop.PreferencesStore.InMemory()).SetModeCommand.Execute(mode);
        var vm = new SuperAdminsViewModel(api);
        await vm.RefreshAsync();
        var window = new Window { Width = 1100, Height = 640, Content = new SuperAdminsView { DataContext = vm } };
        window.Show();
        Save(window, $"superadmins-{suffix}");
        vm.NewCommand.Execute(null);
        await Task.Delay(300);
        Save(window, $"superadmins-alta-{suffix}");
        Assert.True(vm.IsFormOpen);
        vm.CloseFormCommand.Execute(null);
        await Task.Delay(300);
        vm.Edit(vm.Rows[0].Info);
        await Task.Delay(300);
        Save(window, $"superadmins-editar-{suffix}");
    }

    private static void Save(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var dir = Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS");
        if (dir is null) return;
        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }
}
