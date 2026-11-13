using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Ventana emergente de la tabla de comunidades:
/// - "admin": cambiar el administrador: alguien ya registrado o una persona nueva (le llega un PIN
///   por correo); pide el PIN de seguridad.
/// - "pin": crear o cambiar el PIN de seguridad (pide la contraseña de la cuenta).
/// - "toggle": activar (con PIN) o desactivar una comunidad (con motivo, el nombre escrito y PIN).
/// </summary>
public partial class CommunityDialogViewModel(ISinaguaApi api, CommunitiesViewModel owner) : ObservableObject
{
    public const string ModeAdmin = "admin";
    public const string ModePin = "pin";
    public const string ModeToggle = "toggle";
    public const string ModeInvite = "invite";

    /// <summary>Si se abrió "crear PIN" antes de cambiar el administrador o desactivar, después se sigue con eso.</summary>
    private Func<Task>? _afterPin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAdminMode), nameof(IsPinMode), nameof(IsToggleMode), nameof(IsInviteMode), nameof(Title))]
    private string _mode = "";

    [ObservableProperty] private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveAdminCommand), nameof(SavePinCommand), nameof(ConfirmToggleCommand), nameof(SendInviteCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(ToggleText), nameof(ToggleButtonText), nameof(ToggleIsDanger), nameof(IsDeactivating),
        nameof(ConfirmNameLabel))]
    private CommunityRowViewModel? _row;

    // Cambiar administrador
    [ObservableProperty] private CommunityUser? _candidate;
    [ObservableProperty] private string _adminPin = "";
    [ObservableProperty] private bool _previousDeactivate = true;
    [ObservableProperty] private string _candidatesStatus = "";

    /// <summary>true: el nuevo administrador es una persona que todavía no está en la app.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdminIsExisting))]
    private bool _adminIsNew;

    [ObservableProperty] private string _newAdminName = "";
    [ObservableProperty] private string _newAdminEmail = "";
    [ObservableProperty] private string _newAdminPhone = "";

    public bool AdminIsExisting
    {
        get => !AdminIsNew;
        set => AdminIsNew = !value;
    }

    // Activar o desactivar
    [ObservableProperty] private string _toggleMotivo = "";
    [ObservableProperty] private string _toggleConfirmName = "";
    [ObservableProperty] private string _togglePin = "";

    /// <summary>Desactivar pide más pasos que activar.</summary>
    public bool IsDeactivating => Row?.IsActive == true;

    public string ConfirmNameLabel => $"Para confirmar, escriba el nombre de la comunidad: {Row?.Name} *";

    // PIN de seguridad
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(PinIntro))]
    private bool _pinIsSet;

    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _newPin = "";
    [ObservableProperty] private string _newPinConfirmation = "";

    // Alta por correo
    [ObservableProperty] private string _inviteName = "";
    [ObservableProperty] private string _inviteEmail = "";
    [ObservableProperty] private bool _inviteAsAdmin;

    public bool InviteAsCobrador
    {
        get => !InviteAsAdmin;
        set => InviteAsAdmin = !value;
    }

    partial void OnInviteAsAdminChanged(bool value) => OnPropertyChanged(nameof(InviteAsCobrador));

    public bool IsInviteMode => Mode == ModeInvite;

    public string InviteIntro => $"Le llegará un correo con un PIN de 6 números para activar su cuenta (vence en 48 horas). Mientras no la active, aparece como «pendiente».";

    public ObservableCollection<CommunityUser> Candidates { get; } = [];

    public bool IsAdminMode => Mode == ModeAdmin;

    public bool IsPinMode => Mode == ModePin;

    public bool IsToggleMode => Mode == ModeToggle;

    public bool HasError => Error is not null;

    public bool HasPreviousAdmin => Row?.HasAdmin == true;

    public bool PreviousCobrador
    {
        get => !PreviousDeactivate;
        set => PreviousDeactivate = !value;
    }

    partial void OnPreviousDeactivateChanged(bool value) => OnPropertyChanged(nameof(PreviousCobrador));

    public string Title => Mode switch
    {
        ModeAdmin => $"Cambiar administrador de {Row?.Name}",
        ModePin => PinIsSet ? "Cambiar mi PIN de seguridad" : "Crear mi PIN de seguridad",
        ModeToggle => Row?.IsActive == true ? $"¿Desactivar {Row?.Name}?" : $"¿Activar {Row?.Name}?",
        ModeInvite => $"Dar de alta por correo en {Row?.Name}",
        _ => "",
    };

    public string PinIntro => PinIsSet
        ? "Escriba la contraseña de su cuenta y el PIN nuevo de 6 números."
        : "Antes de cambiar administradores necesita un PIN de 6 números. Se lo pediremos cada vez, para que nadie más lo haga con su sesión abierta.";

    public string ToggleText => Row?.IsActive == true
        ? "Nadie de esta comunidad podrá entrar ni enviar o recibir datos hasta que la vuelva a activar. No se borra nada. El motivo queda en la bitácora."
        : "La comunidad podrá volver a entrar y sincronizar como antes.";

    public string ToggleButtonText => Row?.IsActive == true ? "Sí, desactivar" : "Sí, activar";

    public bool ToggleIsDanger => Row?.IsActive == true;

    public async Task OpenChangeAdminAsync(CommunityRowViewModel row)
    {
        Reset();
        Row = row;
        OnPropertyChanged(nameof(HasPreviousAdmin));
        if (!await EnsurePinAsync(row, () => OpenChangeAdminAsync(row), "cambiar el administrador"))
        {
            return;
        }

        Mode = ModeAdmin;
        IsOpen = true;
        await LoadCandidatesAsync(row);
        // Si no hay a quién elegir, lo más seguro es que sea alguien nuevo.
        AdminIsNew = Candidates.Count == 0;
    }

    /// <summary>
    /// Revisa que el superadministrador ya tenga PIN de seguridad; si no, abre "crear PIN" y al
    /// guardarlo sigue con lo que iba a hacer. Devuelve false si no se puede seguir ahora.
    /// </summary>
    private async Task<bool> EnsurePinAsync(CommunityRowViewModel row, Func<Task> then, string what)
    {
        try
        {
            var status = await api.GetSecurityPinStatusAsync();
            if (!status.IsSet)
            {
                await OpenPinAsync(row);
                _afterPin = then;
                return false;
            }
            return true;
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            FormAlertViewModel.Current.ShowError($"Sin conexión: para {what} se necesita internet.");
            return false;
        }
        catch (ApiException ex)
        {
            FormAlertViewModel.Current.ShowError(ex.Message);
            return false;
        }
    }

    private async Task LoadCandidatesAsync(CommunityRowViewModel row)
    {
        Candidates.Clear();
        CandidatesStatus = "Cargando personas…";
        try
        {
            var users = await api.ListCommunityUsersAsync(row.Community.Id);
            foreach (var user in users.Where(u => u.IsActive && u.Role != "administrador" && u.Status != "pending"))
            {
                Candidates.Add(user);
            }
            CandidatesStatus = Candidates.Count == 0
                ? "No hay otras personas activas en esta comunidad: elija «Persona nueva»."
                : "";
        }
        catch (Exception ex) when (IsOffline(ex) || ex is ApiException)
        {
            CandidatesStatus = ex is ApiException api ? api.Message : "Sin conexión: no se pudo cargar la lista.";
        }
    }

    public async Task OpenPinAsync(CommunityRowViewModel? row)
    {
        Reset();
        Row = row;
        try
        {
            PinIsSet = (await api.GetSecurityPinStatusAsync()).IsSet;
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            FormAlertViewModel.Current.ShowError("Sin conexión: para guardar el PIN se necesita internet.");
            return;
        }
        catch (ApiException ex)
        {
            FormAlertViewModel.Current.ShowError(ex.Message);
            return;
        }

        Mode = ModePin;
        IsOpen = true;
    }

    public void OpenInvite(CommunityRowViewModel row)
    {
        Reset();
        Row = row;
        // Si la comunidad no tiene administrador, lo más probable es que sea para eso.
        InviteAsAdmin = !row.HasAdmin;
        Mode = ModeInvite;
        IsOpen = true;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SendInviteAsync()
    {
        if (Row is null)
        {
            return;
        }
        var email = InviteEmail.Trim().ToLowerInvariant();
        var check = FormCheck.New()
            .When(InviteName.Trim().Length < 3, "InviteName", "Escriba el nombre completo")
            .When(!Sinagua.Core.Users.Registration.IsEmail(email), "InviteEmail", "Escriba un correo válido");
        if (check.Warn())
        {
            return;
        }

        await RunAsync(async () =>
        {
            var role = InviteAsAdmin ? "administrador" : "cobrador";
            var result = await api.InviteAsync(Row.Community.Id, new InviteRequest(InviteName.Trim(), email, role));
            IsOpen = false;
            await owner.AfterDialogAsync($"Le enviamos a {result.Email} un PIN para activar su cuenta de {role}. Vence en {result.ExpiresHours} horas.");
        });
    }

    public async Task OpenToggleActiveAsync(CommunityRowViewModel row)
    {
        Reset();
        Row = row;
        if (!await EnsurePinAsync(row, () => OpenToggleActiveAsync(row), row.IsActive ? "desactivar la comunidad" : "activar la comunidad"))
        {
            return;
        }
        Mode = ModeToggle;
        IsOpen = true;
    }

    private bool CanSave() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAdminAsync()
    {
        if (Row is null)
        {
            return;
        }
        var email = NewAdminEmail.Trim().ToLowerInvariant();
        var phone = Sinagua.Core.Users.Registration.NormalizePhone(NewAdminPhone);
        var check = AdminIsNew
            ? FormCheck.New()
                .When(NewAdminName.Trim().Length < 3, "NewAdminName", "Escriba el nombre completo del nuevo administrador")
                .When(!Sinagua.Core.Users.Registration.IsEmail(email), "NewAdminEmail", "Escriba un correo válido: ahí le llega el PIN para activar su cuenta")
                .When(phone.Length > 0 && phone.Length != Sinagua.Core.Users.Registration.PhoneDigits, "NewAdminPhone", "El teléfono debe tener 10 dígitos")
                .Text(AdminPin, "AdminPin", "Escriba su PIN de seguridad (6 números)")
            : FormCheck.New()
                .When(Candidate is null, "Candidate", "Elija a la persona que será el nuevo administrador")
                .Text(AdminPin, "AdminPin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        await RunAsync(async () =>
        {
            var request = AdminIsNew
                ? new ChangeAdminRequest(null, AdminPin.Trim(), PreviousDeactivate ? "deactivate" : "cobrador",
                    new NewAdminRequestData(NewAdminName.Trim(), email, phone.Length > 0 ? phone : null))
                : new ChangeAdminRequest(Candidate!.Id, AdminPin.Trim(), PreviousDeactivate ? "deactivate" : "cobrador");
            var result = await api.ChangeCommunityAdminAsync(Row.Community.Id, request);
            var name = Row.Name;
            IsOpen = false;
            await owner.AfterDialogAsync(result.Admin.Status == "pending"
                ? $"Listo: {result.Admin.Name} es el nuevo administrador de {name}. Le enviamos a {result.Admin.Email} un PIN para activar su cuenta."
                : $"Listo: {result.Admin.Name} ahora es el administrador de {name}.");
        }, clearPin: () => AdminPin = "");
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SavePinAsync()
    {
        var check = FormCheck.New()
            .Text(Password, "Password", "Escriba la contraseña de su cuenta")
            .When(NewPin.Trim().Length != 6 || !NewPin.Trim().All(char.IsDigit), "NewPin", "El PIN debe tener 6 números")
            .When(NewPin.Trim() != NewPinConfirmation.Trim(), "NewPinConfirmation", "Los dos PIN no son iguales");
        if (check.Warn())
        {
            return;
        }

        await RunAsync(async () =>
        {
            await api.SetSecurityPinAsync(new SetSecurityPinRequest(Password, NewPin.Trim(), NewPinConfirmation.Trim()));
            var then = _afterPin;
            IsOpen = false;
            if (then is not null)
            {
                await then();
                return;
            }
            await owner.AfterDialogAsync("Su PIN de seguridad quedó guardado.");
        });
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task ConfirmToggleAsync()
    {
        if (Row is null)
        {
            return;
        }
        var activate = !Row.IsActive;
        var check = activate
            ? FormCheck.New().Text(TogglePin, "TogglePin", "Escriba su PIN de seguridad (6 números)")
            : FormCheck.New()
                .When(ToggleMotivo.Trim().Length < 10, "ToggleMotivo", "Escriba por qué se desactiva (al menos 10 letras)")
                .When(!string.Equals(ToggleConfirmName.Trim(), Row.Name.Trim(), StringComparison.CurrentCultureIgnoreCase),
                    "ToggleConfirmName", $"Escriba el nombre tal cual: {Row.Name}")
                .Text(TogglePin, "TogglePin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        await RunAsync(async () =>
        {
            var name = Row.Name;
            await api.SetCommunityActiveAsync(Row.Community.Id, activate, activate
                ? new SetCommunityActiveRequest(TogglePin.Trim())
                : new SetCommunityActiveRequest(TogglePin.Trim(), ToggleMotivo.Trim(), ToggleConfirmName.Trim()));
            IsOpen = false;
            await owner.AfterDialogAsync(activate
                ? $"{name} está activa otra vez: ya pueden entrar y sincronizar."
                : $"{name} quedó desactivada: nadie de ella puede entrar ni sincronizar hasta que la active.");
        }, clearPin: () => TogglePin = "");
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        Reset();
    }

    private async Task RunAsync(Func<Task> action, Action? clearPin = null)
    {
        IsBusy = true;
        Error = null;
        try
        {
            await action();
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            Error = "Sin conexión: esto se hace con internet. Intente de nuevo cuando vuelva.";
        }
        catch (ApiException ex)
        {
            Error = ex.Describe();
            if (ex.Code is "pin_invalid" or "pin_locked")
            {
                clearPin?.Invoke();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Reset()
    {
        Error = null;
        Candidate = null;
        AdminPin = Password = NewPin = NewPinConfirmation = InviteName = InviteEmail = "";
        NewAdminName = NewAdminEmail = NewAdminPhone = ToggleMotivo = ToggleConfirmName = TogglePin = "";
        AdminIsNew = false;
        PreviousDeactivate = true;
        _afterPin = null;
        CandidatesStatus = "";
    }

    private static bool IsOffline(Exception ex) => ex is HttpRequestException or TaskCanceledException;
}
