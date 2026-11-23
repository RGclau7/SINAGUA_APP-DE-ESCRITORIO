using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Api;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Mi perfil: la foto que subió al activar su cuenta y sus datos, sin poder editarlos.</summary>
public class ProfileTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    [AvaloniaFact]
    public async Task Shows_photo_and_data_and_puts_the_photo_in_the_menu()
    {
        using var app = PerfilesScreenshotTests.Start();
        app.Api.FotoPerfil = Convert.FromBase64String(Png);
        app.Api.Perfil = new PerfilInfo("Lupita Hernández Ruiz", "Lupita", "Hernández", "Ruiz", "admin@sanisidro.mx",
            "4151234567", "Calle Hidalgo 12", "administrador", "San Isidro", DateTimeOffset.Parse("2026-11-09T10:00:00Z"), null, true);
        var shell = await PerfilesScreenshotTests.LoginAsync(app, "admin@sanisidro.mx", "administrador");
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.HasAvatarPhoto);

        shell.OpenPerfilCommand.Execute(null);
        var perfil = Assert.IsType<ProfileViewModel>(shell.CurrentContent);
        await perfil.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(perfil.HasPhoto);
        Assert.Equal("Lupita Hernández Ruiz", perfil.Name);
        Assert.Contains(perfil.Fields, f => f.Label == "Teléfono" && f.Value == "4151234567");
        Assert.Contains(perfil.Fields, f => f.Label == "Comunidad" && f.Value == "San Isidro");
        Assert.DoesNotContain(perfil.Fields, f => f.Label == "Última entrada"); // sin dato, no se muestra
        Assert.False(shell.Modules.First(m => m.Title == ModuleViewModel.PerfilKey).InMenu);
        PerfilesScreenshotTests.Save(app.Window, "mi-perfil");
    }

    [AvaloniaFact]
    public async Task Without_photo_shows_initials_and_offline_shows_session_data()
    {
        using var app = PerfilesScreenshotTests.Start();
        var shell = await PerfilesScreenshotTests.LoginAsync(app, "admin@sanisidro.mx", "administrador");
        Assert.False(shell.HasAvatarPhoto);
        app.Api.Offline = true;
        shell.OpenPerfilCommand.Execute(null);
        var perfil = Assert.IsType<ProfileViewModel>(shell.CurrentContent);
        await perfil.RefreshAsync();
        Assert.False(perfil.HasPhoto);
        Assert.True(perfil.HasNotice);
        Assert.Contains(perfil.Fields, f => f.Label == "Correo" && f.Value == "admin@sanisidro.mx");
    }
}
