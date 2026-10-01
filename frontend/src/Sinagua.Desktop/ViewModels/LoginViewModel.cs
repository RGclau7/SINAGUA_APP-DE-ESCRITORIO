using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Inicio de sesión. Con red valida en la API; sin red, solo entra quien ya inició sesión
/// antes en este equipo.
/// </summary>
public partial class LoginViewModel(AuthService auth, Action<UserSession> onLoggedIn, string? notice = null) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _email = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _password = "";

    [ObservableProperty]
    private string? _errorMessage;

    public string? Notice { get; } = notice;

    private bool CanLogin() => !string.IsNullOrWhiteSpace(Email) && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        ErrorMessage = null;
        var result = await auth.LoginAsync(Email, Password);
        Password = "";

        if (result.Success)
        {
            onLoggedIn(result.Session!);
        }
        else
        {
            ErrorMessage = result.Error;
        }
    }
}
