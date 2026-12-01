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
        Assert.Equal("Claudia Ramírez", me.Name);
        Assert.True(me.IsMe);
        Assert.Equal("Activo", me.EstadoLabel);
        Assert.Equal("1 superadministrador", vm.ListStatus);

        // Sin PIN de seguridad: dice dónde crearlo.
        Assert.True(vm.CanManage);
        vm.NewCommand.Execute(null);
        Assert.All(vm.PermisoOptions, o => Assert.False(o.IsChecked));
        Assert.All(vm.PermisoOptions, o => Assert.True(o.IsEnabled));
        Assert.Equal(false, vm.TodosLosPermisos);
        vm.TodosLosPermisos = true;
        Assert.All(vm.PermisoOptions, o => Assert.True(o.IsChecked));
        vm.TodosLosPermisos = false;
        vm.PermisoOptions.Single(o => o.Key == SuperPermisos.Estadisticas).IsChecked = true;
        vm.PermisoOptions.Single(o => o.Key == SuperPermisos.ComunidadesAlta).IsChecked = true;
        Assert.Null(vm.TodosLosPermisos); // solo algunos
        
        vm.FormPhone = "415 555 0101";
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
        Assert.Equal([SuperPermisos.ComunidadesAlta, SuperPermisos.Estadisticas], api.SuperAdmins.Single(x => x.Email == "jordan@sinagua.mx").Permisos);
        Assert.Equal("2 permisos de 6", nuevo.PermisosLabel);
        Assert.Equal("415 555 0101", nuevo.Phone);
        Assert.Equal("Todos los permisos", vm.Rows.Single(r => r.Info.IsMe).PermisosLabel);
        Assert.Equal("2 superadministradores", vm.ListStatus);

        vm.IsFilterPending = true;
        Assert.Equal("jordan@sinagua.mx", Assert.Single(vm.Rows).Email);
        vm.IsFilterAll = true;
        vm.Search = "claudia";
        Assert.Single(vm.Rows);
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

        // Clic en su propia fila: primero la ficha solo para leer; «Editar» la abre para cambiarla.
        vm.SelectedRow = vm.Rows.Single(r => r.Info.IsMe);
        Assert.True(vm.IsFormOpen);
        Assert.True(vm.IsViewing);
        Assert.False(vm.IsFormMode);
        Assert.Equal("Superadministrador", vm.FormTitle);
        Assert.Equal("CR", vm.ViewInitials);
        Assert.Equal("Sin teléfono", vm.ViewPhone);
        Assert.All(vm.ViewPermisos, p => Assert.True(p.Tiene));
        Assert.True(vm.CanEditViewing);
        Assert.Null(vm.SelectedRow);
        vm.EditViewingCommand.Execute(null);
        Assert.False(vm.IsViewing);
        Assert.Equal("Editar superadministrador", vm.FormTitle);
        Assert.Equal("Guardar", vm.SendLabel);
        vm.FormName = "Claudia Abigail Ramírez";
        vm.FormPhone = "(415) 111-2233";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.False(vm.IsFormOpen);
        Assert.Equal("Sus datos quedaron guardados.", vm.Notice);
        var yo = vm.Rows.Single(r => r.Info.IsMe);
        Assert.Equal("Claudia Abigail Ramírez", yo.Name);
        Assert.Equal("415 111 2233", yo.Phone);

        // Los de otro superadministrador; un teléfono incompleto no se manda.
        vm.Edit(vm.Rows.Single(r => r.Email == "jordan@sinagua.mx").Info);
        Assert.Equal("Editar superadministrador", vm.FormTitle);
        vm.FormName = "Jordan Cázares Elías";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal("Los datos de Jordan Cázares Elías quedaron guardados.", vm.Notice);
        Assert.Contains(vm.Rows, r => r.Name == "Jordan Cázares Elías");
    }

    [AvaloniaFact]
    public async Task Without_the_permission_only_edits_own_data_and_cannot_change_own_permissions()
    {
        var api = new FakeApi { SecurityPin = "482913" };
        api.SuperAdmins.Add(new SuperAdminInfo(Guid.NewGuid(), "Mira", "mira@sinagua.mx", "active", true, null, [SuperPermisos.Estadisticas]));
        api.SuperAdmins.Add(new SuperAdminInfo(Guid.NewGuid(), "Claudia", "claudia@sinagua.mx", "active", false));
        var vm = new SuperAdminsViewModel(api);
        await vm.RefreshAsync();

        Assert.False(vm.CanManage);
        Assert.False(vm.NewCommand.CanExecute(null));
        Assert.Equal("1 permiso de 6", vm.Rows.Single(r => r.Info.IsMe).PermisosLabel);

        // Puede ver la ficha de otro, pero sin «Editar».
        vm.SelectedRow = vm.Rows.Single(r => r.Email == "claudia@sinagua.mx");
        Assert.True(vm.IsViewing);
        Assert.False(vm.CanEditViewing);
        vm.CloseFormCommand.Execute(null);
        vm.Edit(vm.Rows.Single(r => r.Email == "claudia@sinagua.mx").Info);
        Assert.False(vm.IsFormOpen);
        Assert.Contains("no tiene permiso", vm.Notice);
        vm.SelectedRow = vm.Rows.Single(r => r.Info.IsMe);
        Assert.Equal([false, false, false, true, false, false], vm.ViewPermisos.Select(p => p.Tiene).ToArray()); // solo estadísticas
        Assert.True(vm.CanEditViewing);
        vm.CloseFormCommand.Execute(null);

        vm.Edit(vm.Rows.Single(r => r.Info.IsMe).Info);
        Assert.True(vm.IsFormOpen);
        Assert.All(vm.PermisoOptions, o => Assert.False(o.IsEnabled));
        Assert.True(vm.PermisoOptions.Single(o => o.Key == SuperPermisos.Estadisticas).IsChecked);
        Assert.Equal("Solo otro superadministrador puede cambiar sus permisos.", vm.PermisosHelp);
        Assert.True(vm.ShowPermisosHelp);
        vm.FormName = "Mira Pérez";
        vm.FormPin = "482913";
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal([SuperPermisos.Estadisticas], api.SuperAdmins.Single(x => x.IsMe).Permisos);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Page_renders_list_and_form(ThemeMode mode, string suffix)
    {
        var api = Api();
        api.SuperAdmins.Add(new SuperAdminInfo(Guid.NewGuid(), "Jordan Cázares", "jordan@sinagua.mx", "pending", false, null, [SuperPermisos.ComunidadesAlta, SuperPermisos.Estadisticas]));
        new ThemeViewModel(Sinagua.Desktop.PreferencesStore.InMemory()).SetModeCommand.Execute(mode);
        var vm = new SuperAdminsViewModel(api);
        await vm.RefreshAsync();
        var window = new Window { Width = 1100, Height = 900, Content = new SuperAdminsView { DataContext = vm } };
        window.Show();
        Save(window, $"superadmins-{suffix}");
        vm.NewCommand.Execute(null);
        vm.FormName = "María López";
        vm.PermisoOptions[0].IsChecked = true;
        vm.PermisoOptions[3].IsChecked = true;
        await Task.Delay(300);
        Save(window, $"superadmins-alta-{suffix}");
        Assert.True(vm.IsFormOpen);
        vm.CloseFormCommand.Execute(null);
        await Task.Delay(300);
        vm.View(vm.Rows.Single(r => r.Email == "jordan@sinagua.mx").Info);
        await Task.Delay(300);
        Save(window, $"superadmins-ficha-{suffix}");
        vm.EditViewingCommand.Execute(null);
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
