using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Api;
using Sinagua.Desktop.Services;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Aviso de privacidad y acuerdo del comité: se piden al entrar con internet, antes del panel.</summary>
public class LegalConsentTests
{
    private static async Task<LoginViewModel> Login(PerfilesScreenshotTests.App app, string email, string panel, params string[] pendientes)
    {
        var user = app.Api.AddUser(email, "clave-correcta", panel: panel);
        app.Api.Users[email] = ("clave-correcta", user with { LegalPendiente = pendientes });
        var login = (LoginViewModel)app.Vm.CurrentPage;
        login.Email = email;
        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        return login;
    }

    [AvaloniaFact]
    public async Task Admin_must_accept_aviso_and_acuerdo_before_the_panel()
    {
        using var app = PerfilesScreenshotTests.Start();
        await Login(app, "admin@sanisidro.mx", "administrador", LegalDocs.Aviso, LegalDocs.Acuerdo);

        var consent = Assert.IsType<LegalConsentViewModel>(app.Vm.CurrentPage);
        Assert.True(consent.NeedsAviso);
        Assert.True(consent.NeedsAcuerdo);
        Assert.Contains("San Isidro", consent.AcuerdoText);
        PerfilesScreenshotTests.Save(app.Window, "aviso-privacidad-admin-claro");

        consent.AcceptsAviso = true;
        Assert.False(consent.AcceptCommand.CanExecute(null)); // falta el acuerdo
        consent.AcceptsAcuerdo = true;
        await consent.AcceptCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([LegalDocs.Aviso, LegalDocs.Acuerdo], app.Api.LegalAccepted);
        Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Cobrador_only_sees_the_aviso()
    {
        using var app = PerfilesScreenshotTests.Start();
        await Login(app, "juan@sanisidro.mx", "cobrador", LegalDocs.Aviso);

        var consent = Assert.IsType<LegalConsentViewModel>(app.Vm.CurrentPage);
        Assert.False(consent.NeedsAcuerdo);
        consent.AcceptsAviso = true;
        await consent.AcceptCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([LegalDocs.Aviso], app.Api.LegalAccepted);
        Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Without_pending_documents_goes_straight_to_the_panel()
    {
        using var app = PerfilesScreenshotTests.Start();
        await Login(app, "admin@sanisidro.mx", "administrador");
        Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Not_now_closes_the_session()
    {
        using var app = PerfilesScreenshotTests.Start();
        await Login(app, "admin@sanisidro.mx", "administrador", LegalDocs.Aviso, LegalDocs.Acuerdo);
        var consent = Assert.IsType<LegalConsentViewModel>(app.Vm.CurrentPage);
        await consent.ExitCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.IsType<LoginViewModel>(app.Vm.CurrentPage);
        Assert.Empty(app.Api.LegalAccepted);
    }

    [AvaloniaFact]
    public async Task Offline_only_enters_who_already_accepted_on_this_computer()
    {
        using var app = PerfilesScreenshotTests.Start();
        // Entró con internet pero dijo "Ahora no": sin internet tampoco puede continuar.
        await Login(app, "admin@sanisidro.mx", "administrador", LegalDocs.Aviso, LegalDocs.Acuerdo);
        await Assert.IsType<LegalConsentViewModel>(app.Vm.CurrentPage).ExitCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        app.Api.Offline = true;
        var login = await Relogin(app, "admin@sanisidro.mx");
        Assert.IsType<LoginViewModel>(app.Vm.CurrentPage);
        Assert.Contains("aviso de privacidad", ((LoginViewModel)app.Vm.CurrentPage).Notice);

        // Con internet lo acepta; desde entonces ya entra sin internet.
        app.Api.Offline = false;
        await Relogin(app, "admin@sanisidro.mx");
        var consent = Assert.IsType<LegalConsentViewModel>(app.Vm.CurrentPage);
        consent.AcceptsAviso = consent.AcceptsAcuerdo = true;
        await consent.AcceptCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var shell = Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
        await shell.LogoutCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        app.Api.Offline = true;
        app.Api.Users["admin@sanisidro.mx"] = (app.Api.Users["admin@sanisidro.mx"].Password, app.Api.Users["admin@sanisidro.mx"].User with { LegalPendiente = [] });
        await Relogin(app, "admin@sanisidro.mx");
        Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
    }

    private static async Task<LoginViewModel> Relogin(PerfilesScreenshotTests.App app, string email)
    {
        var login = (LoginViewModel)app.Vm.CurrentPage;
        login.Email = email;
        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        return login;
    }

    [Fact]
    public void Links_use_the_api_server_and_only_http()
    {
        LegalLinks.Configure("https://api.sinagua.mx/api/v1/");
        Assert.Equal("https://api.sinagua.mx/privacidad", LegalLinks.Plataforma.AbsoluteUri);
        var id = Guid.NewGuid();
        Assert.Equal($"https://api.sinagua.mx/privacidad/comunidad/{id}", LegalLinks.Comunidad(id).AbsoluteUri);
        LegalLinks.Configure("file:///etc/passwd");
        Assert.Equal("https", LegalLinks.Plataforma.Scheme);
        LegalLinks.Configure("http://localhost:8081/api/v1/");
    }
}
