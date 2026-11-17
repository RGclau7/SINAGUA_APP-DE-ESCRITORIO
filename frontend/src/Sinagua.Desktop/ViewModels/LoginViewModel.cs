using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Inicio de sesión. Con red valida en la API; sin red, solo entra quien ya inició sesión
/// antes en este equipo. Si un administrador entra por primera vez en este equipo, se le pide el
/// código que llegó a su correo. Desde aquí también se activa una cuenta nueva con su PIN.
/// </summary>
public partial class LoginViewModel(AuthService auth, Action<UserSession> onLoggedIn, ThemeViewModel theme, string? notice = null) : ViewModelBase
{
    public const long PhotoMaxBytes = 5 * 1024 * 1024;

    public ThemeViewModel Theme { get; } = theme;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand), nameof(ActivateCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _email = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _password = "";

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Paso del código del correo (administrador en un equipo nuevo).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPasswordStep))]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private bool _needsCode;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _code = "";

    [ObservableProperty] private string? _codeMessage;

    // Activar mi cuenta
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginMode))]
    private bool _isActivating;

    [ObservableProperty] private string _activationEmail = "";
    [ObservableProperty] private string _activationPin = "";
    [ObservableProperty] private string _activationPassword = "";
    [ObservableProperty] private string _activationPasswordConfirmation = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoName), nameof(HasPhoto))]
    private string? _photoPath;

    [ObservableProperty] private string? _activationError;

    public string? Notice { get; set; } = notice;

    public bool IsLoginMode => !IsActivating;

    public bool IsPasswordStep => !NeedsCode;

    public bool HasPhoto => PhotoPath is not null;

    public string PhotoName => PhotoPath is null ? "Ninguna foto elegida" : Path.GetFileName(PhotoPath);

    private bool CanLogin() => !IsBusy && !string.IsNullOrWhiteSpace(Email) && Password.Length > 0 && (!NeedsCode || Code.Trim().Length > 0);

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        var result = await auth.LoginAsync(Email, Password, NeedsCode ? Code : null);
        IsBusy = false;

        if (result.Success)
        {
            Password = "";
            Code = "";
            NeedsCode = false;
            onLoggedIn(result.Session!);
            return;
        }

        if (result.NeedsCode)
        {
            // La contraseña se queda en memoria solo para este segundo paso.
            NeedsCode = true;
            Code = "";
            CodeMessage = result.Error + " Escríbelo para entrar.";
            return;
        }

        if (!NeedsCode)
        {
            Password = "";
        }
        else
        {
            Code = "";
        }
        ErrorMessage = result.Error;
    }

    /// <summary>Vuelve a pedir el código (manda uno nuevo al correo).</summary>
    /// <summary>Abre el aviso de privacidad de SINAGUA en el navegador.</summary>
    [RelayCommand]
    private static void OpenPrivacy() => Services.LegalLinks.Open(Services.LegalLinks.Plataforma);

    [RelayCommand]
    private async Task ResendCodeAsync()
    {
        Code = "";
        NeedsCode = false;
        await LoginAsync();
    }

    [RelayCommand]
    private void CancelCode()
    {
        NeedsCode = false;
        Code = "";
        Password = "";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void ShowActivation()
    {
        ActivationEmail = Email.Trim();
        ActivationError = null;
        IsActivating = true;
    }

    [RelayCommand]
    private void ShowLogin()
    {
        IsActivating = false;
        ActivationPin = ActivationPassword = ActivationPasswordConfirmation = "";
        PhotoPath = null;
    }

    /// <summary>La vista elige el archivo; aquí se revisa el tipo, se reduce su peso y se revisa el tamaño.</summary>
    public string? SetPhoto(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png"))
        {
            return "La foto debe ser JPG o PNG.";
        }
        path = Services.PhotoShrinker.Shrink(path);
        if (new FileInfo(path).Length > PhotoMaxBytes)
        {
            return "La foto pesa demasiado: máximo 5 MB.";
        }
        PhotoPath = path;
        return null;
    }

    private bool CanActivate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanActivate))]
    private async Task ActivateAsync()
    {
        ActivationError = null;
        var pin = new string(ActivationPin.Where(char.IsDigit).ToArray());
        var check = FormCheck.New()
            .When(!Sinagua.Core.Users.Registration.IsEmail(ActivationEmail.Trim().ToLowerInvariant()), "ActivationEmail", "Escriba su correo")
            .When(pin.Length != 6, "ActivationPin", "Escriba el PIN de 6 números que le llegó al correo")
            .When(ActivationPassword.Length < 10, "ActivationPassword", "La contraseña debe tener al menos 10 caracteres")
            .When(ActivationPassword != ActivationPasswordConfirmation, "ActivationPasswordConfirmation", "Las dos contraseñas no son iguales")
            .When(PhotoPath is null, "PhotoButton", "Suba su foto o una foto de su identificación");
        if (check.Warn())
        {
            return;
        }

        IsBusy = true;
        var error = await auth.ActivateAccountAsync(new ActivateAccountRequest(ActivationEmail, pin, ActivationPassword, ActivationPasswordConfirmation, PhotoPath!));
        IsBusy = false;
        if (error is not null)
        {
            ActivationError = error;
            ActivationPin = "";
            return;
        }

        Email = ActivationEmail.Trim().ToLowerInvariant();
        ShowLogin();
        Notice = "¡Listo! Tu cuenta ya está activa. Entra con tu correo y la contraseña que creaste.";
        OnPropertyChanged(nameof(Notice));
    }
}
