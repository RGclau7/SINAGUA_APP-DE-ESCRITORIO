using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Pantalla de inicio de sesión. M0 solo deja el formulario; la autenticación real
/// (Sanctum, bloqueo tras 5 intentos, sesión sin red) llega en M1.
/// </summary>
public partial class LoginViewModel(Action<string> onLoggedIn) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _email = "";

    [ObservableProperty]
    private string _password = "";

    private bool CanLogin() => !string.IsNullOrWhiteSpace(Email);

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private void Login() => onLoggedIn(Email.Trim());
}
