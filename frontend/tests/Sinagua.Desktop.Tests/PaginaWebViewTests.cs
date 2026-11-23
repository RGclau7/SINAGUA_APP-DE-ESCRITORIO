using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Administrador: decide si su comunidad sale en la página web, con foto y ubicación.</summary>
public class PaginaWebViewTests
{
    private static async Task<PaginaWebViewModel> Open(PerfilesScreenshotTests.App app)
    {
        var shell = await PerfilesScreenshotTests.LoginAsync(app, "admin@sanisidro.mx", "administrador");
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.PaginaWebKey);
        var vm = Assert.IsType<PaginaWebViewModel>(shell.CurrentContent);
        await vm.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return vm;
    }

    [AvaloniaFact]
    public async Task Admin_publishes_with_location_and_photo()
    {
        using var app = PerfilesScreenshotTests.Start();
        var vm = await Open(app);
        Assert.True(vm.IsReady);
        Assert.False(vm.Publicar);
        Assert.Equal("SI", vm.Iniciales);
        PerfilesScreenshotTests.Save(app.Window, "pagina-web-sin-publicar");

        vm.Ubicacion = "https://www.google.com/maps/place/San+Isidro/@21.1561,-100.9312,15z";
        vm.Publicar = true; // el interruptor guarda solo
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Api.PaginaWeb.PublicarWeb);
        Assert.Equal(21.1561, app.Api.PaginaWeb.Lat);
        Assert.Equal("21.1561, -100.9312", vm.Ubicacion);
        Assert.True(vm.HasLink);

        var foto = Path.Combine(Path.GetTempPath(), $"pozo-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(foto, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        await vm.UseFotoAsync(foto);
        Assert.Equal(foto, app.Api.FotoSubida);
        Assert.True(vm.TieneFoto);
        PerfilesScreenshotTests.Save(app.Window, "pagina-web-publicada");

        await vm.QuitarFotoCommand.ExecuteAsync(null);
        Assert.False(vm.TieneFoto);
        Assert.Null(app.Api.FotoSubida);
    }

    [AvaloniaFact]
    public async Task Bad_location_or_big_photo_shows_a_message_and_sends_nothing()
    {
        using var app = PerfilesScreenshotTests.Start();
        var vm = await Open(app);

        vm.Ubicacion = "por la tienda";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Null(app.Api.PaginaWeb.Lat);

        var grande = Path.Combine(Path.GetTempPath(), $"grande-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(grande, new byte[3 * 1024 * 1024]);
        await vm.UseFotoAsync(grande);
        Assert.Contains("2 MB", vm.Error);
        Assert.Null(app.Api.FotoSubida);
    }

    private sealed class MapsFake : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Found)
            { Headers = { Location = new Uri("https://www.google.com/maps/place/San+Isidro/@21.1561,-100.9312,15z") } });
    }

    [AvaloniaFact]
    public async Task A_photo_saved_before_is_shown_when_opening_the_module()
    {
        using var app = PerfilesScreenshotTests.Start();
        // Foto subida en otra ocasión (u otra computadora): el escritorio la trae del servidor.
        app.Api.PaginaWeb = app.Api.PaginaWeb with { TieneFoto = true };
        app.Api.FotoGuardada = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var vm = await Open(app);
        Assert.True(vm.TieneFoto);
        Assert.NotNull(vm.Preview);
        Assert.True(vm.HasPreview);
    }

    [AvaloniaFact]
    public async Task If_the_photo_cannot_be_downloaded_the_initials_stay()
    {
        using var app = PerfilesScreenshotTests.Start();
        app.Api.PaginaWeb = app.Api.PaginaWeb with { TieneFoto = true }; // sin bytes: el servidor responde 404
        var vm = await Open(app);
        Assert.True(vm.IsReady);
        Assert.False(vm.HasPreview);
        Assert.False(vm.HasError);
    }

    [AvaloniaFact]
    public async Task Short_google_maps_link_is_followed_to_get_the_location()
    {
        using var app = PerfilesScreenshotTests.Start();
        var vm = new PaginaWebViewModel(app.Api, new MapsFake());
        await vm.RefreshAsync();
        vm.Ubicacion = "https://maps.app.goo.gl/AbC123xyz";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.HasError);
        Assert.Equal(21.1561, app.Api.PaginaWeb.Lat);
        Assert.Equal(-100.9312, app.Api.PaginaWeb.Lng);
        Assert.Equal("21.1561, -100.9312", vm.Ubicacion);
    }

    [AvaloniaFact]
    public async Task Without_internet_it_says_so()
    {
        using var app = PerfilesScreenshotTests.Start();
        var vm = await Open(app);
        app.Api.Offline = true;
        await vm.RefreshAsync();
        Assert.False(vm.IsReady);
        Assert.Contains("internet", vm.Status);
    }

    [AvaloniaFact]
    public async Task Cobrador_does_not_see_the_module()
    {
        using var app = PerfilesScreenshotTests.Start();
        var shell = await PerfilesScreenshotTests.LoginAsync(app, "juan@sanisidro.mx", "cobrador");
        Assert.DoesNotContain(shell.Modules, m => m.Title == ModuleViewModel.PaginaWebKey);
    }
}
