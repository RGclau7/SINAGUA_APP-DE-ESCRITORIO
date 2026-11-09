using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Fase 2: activar cuenta con PIN, foto obligatoria y código del correo para el administrador.</summary>
public class ActivationTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly FakeApi _api = new();
    private readonly AuthService _auth;
    private readonly List<UserSession> _logged = [];

    public ActivationTests()
    {
        var connectivity = new ConnectivityMonitor(_api);
        var sync = new SyncService(_db, _api, [new UsersChangeApplier()]);
        _auth = new AuthService(_db, _api, new InMemoryTokenStore(), connectivity, sync);
    }

    public void Dispose() => _db.Dispose();

    private LoginViewModel Login() => new(_auth, s => _logged.Add(s), new ThemeViewModel(PreferencesStore.InMemory()));

    private static string Photo(string ext = ".png", int bytes = 100)
    {
        var path = Path.Combine(Path.GetTempPath(), $"foto-{Guid.NewGuid()}{ext}");
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [AvaloniaFact]
    public async Task Admin_on_a_new_device_types_the_emailed_code_once()
    {
        _api.AddUser("lupita@sanisidro.mx", "clave-correcta");
        _api.TwoFactorCode = "482913";
        var vm = Login();
        vm.Email = "lupita@sanisidro.mx";
        vm.Password = "clave-correcta";

        await vm.LoginCommand.ExecuteAsync(null);
        Assert.True(vm.NeedsCode);
        Assert.Contains("us•••@sanisidro.mx", vm.CodeMessage);
        Assert.Empty(_logged);

        vm.Code = "000000";
        await vm.LoginCommand.ExecuteAsync(null);
        Assert.Contains("no es correcto", vm.ErrorMessage);
        Assert.True(vm.NeedsCode);

        vm.Code = "482913";
        await vm.LoginCommand.ExecuteAsync(null);
        Assert.Single(_logged);

        // En este equipo ya no lo vuelve a pedir.
        await _auth.LogoutAsync();
        var again = Login();
        again.Email = "lupita@sanisidro.mx";
        again.Password = "clave-correcta";
        await again.LoginCommand.ExecuteAsync(null);
        Assert.False(again.NeedsCode);
        Assert.Equal(2, _logged.Count);
        Assert.Equal(1, _api.CodesSent);
    }

    [AvaloniaFact]
    public async Task Activation_needs_pin_password_and_photo()
    {
        var vm = Login();
        vm.ShowActivationCommand.Execute(null);
        Assert.True(vm.IsActivating);

        await vm.ActivateCommand.ExecuteAsync(null);
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("foto"));
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("PIN"));
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        Assert.Equal("La foto debe ser JPG o PNG.", vm.SetPhoto(Photo(".gif")));
        Assert.Equal("La foto pesa demasiado: máximo 5 MB.", vm.SetPhoto(Photo(".jpg", 6 * 1024 * 1024)));
        Assert.Null(vm.SetPhoto(Photo(".jpg")));
        Assert.Empty(_api.Activations);
    }

    [AvaloniaFact]
    public async Task Expired_pin_shows_the_message_and_a_good_one_activates()
    {
        _api.ActivationPins["rosa@sanisidro.mx"] = "246810";
        var vm = Login();
        vm.ShowActivationCommand.Execute(null);
        vm.ActivationEmail = "Rosa@SanIsidro.mx";
        vm.ActivationPin = "135791";
        vm.ActivationPassword = vm.ActivationPasswordConfirmation = "mi-clave-segura";
        vm.SetPhoto(Photo());

        await vm.ActivateCommand.ExecuteAsync(null);
        Assert.Equal("Ese PIN ya venció. Pida uno nuevo al superadministrador.", vm.ActivationError);
        Assert.Equal("", vm.ActivationPin);

        vm.ActivationPin = "246 810";
        await vm.ActivateCommand.ExecuteAsync(null);
        Assert.False(vm.IsActivating);
        Assert.Equal("rosa@sanisidro.mx", vm.Email);
        Assert.Contains("ya está activa", vm.Notice);

        vm.Password = "mi-clave-segura";
        await vm.LoginCommand.ExecuteAsync(null);
        Assert.Single(_logged);
    }
}
