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
/// - "admin": cambiar el administrador (elige a la persona y pide el PIN de seguridad).
/// - "pin": crear o cambiar el PIN de seguridad (pide la contraseña de la cuenta).
/// - "toggle": confirmar activar o desactivar una comunidad.
/// </summary>
public partial class CommunityDialogViewModel(ISinaguaApi api, CommunitiesViewModel owner) : ObservableObject
{
    public const string ModeAdmin = "admin";
    public const string ModePin = "pin";
    public const string ModeToggle = "toggle";

    /// <summary>Si se abrió "crear PIN" antes de cambiar el administrador, después se sigue con eso.</summary>
    private CommunityRowViewModel? _afterPin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAdminMode), nameof(IsPinMode), nameof(IsToggleMode), nameof(Title))]
    private string _mode = "";

    [ObservableProperty] private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveAdminCommand), nameof(SavePinCommand), nameof(ConfirmToggleCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(ToggleText), nameof(ToggleButtonText), nameof(ToggleIsDanger))]
    private CommunityRowViewModel? _row;

    // Cambiar administrador
    [ObservableProperty] private CommunityUser? _candidate;
    [ObservableProperty] private string _adminPin = "";
    [ObservableProperty] private bool _previousDeactivate = true;
    [ObservableProperty] private string _candidatesStatus = "";

    // PIN de seguridad
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(PinIntro))]
    private bool _pinIsSet;

    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _newPin = "";
    [ObservableProperty] private string _newPinConfirmation = "";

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
        _ => "",
    };

    public string PinIntro => PinIsSet
        ? "Escriba la contraseña de su cuenta y el PIN nuevo de 6 números."
        : "Antes de cambiar administradores necesita un PIN de 6 números. Se lo pediremos cada vez, para que nadie más lo haga con su sesión abierta.";

    public string ToggleText => Row?.IsActive == true
        ? "Nadie de esta comunidad podrá entrar ni enviar o recibir datos hasta que la vuelva a activar. No se borra nada."
        : "La comunidad podrá volver a entrar y sincronizar como antes.";

    public string ToggleButtonText => Row?.IsActive == true ? "Sí, desactivar" : "Sí, activar";

    public bool ToggleIsDanger => Row?.IsActive == true;

    public async Task OpenChangeAdminAsync(CommunityRowViewModel row)
    {
        Reset();
        Row = row;
        OnPropertyChanged(nameof(HasPreviousAdmin));

        try
        {
            var status = await api.GetSecurityPinStatusAsync();
            if (!status.IsSet)
            {
                await OpenPinAsync(row);
                return;
            }
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            FormAlertViewModel.Current.ShowError("Sin conexión: para cambiar el administrador se necesita internet.");
            return;
        }
        catch (ApiException ex)
        {
            FormAlertViewModel.Current.ShowError(ex.Message);
            return;
        }

        Mode = ModeAdmin;
        IsOpen = true;
        await LoadCandidatesAsync(row);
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
                ? "No hay otras personas activas en esta comunidad. Agregue primero a la persona."
                : "";
        }
        catch (Exception ex) when (IsOffline(ex) || ex is ApiException)
        {
            CandidatesStatus = ex is ApiException api ? api.Message : "Sin conexión: no se pudo cargar la lista.";
        }
    }

    public async Task OpenPinAsync(CommunityRowViewModel? thenChangeAdminOf)
    {
        Reset();
        _afterPin = thenChangeAdminOf;
        Row = thenChangeAdminOf;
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

    public void OpenToggleActive(CommunityRowViewModel row)
    {
        Reset();
        Row = row;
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
        var check = FormCheck.New()
            .When(Candidate is null, "Candidate", "Elija a la persona que será el nuevo administrador")
            .Text(AdminPin, "AdminPin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = await api.ChangeCommunityAdminAsync(Row.Community.Id,
                new ChangeAdminRequest(Candidate!.Id, AdminPin.Trim(), PreviousDeactivate ? "deactivate" : "cobrador"));
            var name = Row.Name;
            IsOpen = false;
            await owner.AfterDialogAsync($"Listo: {result.Admin.Name} ahora es el administrador de {name}.");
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
                await OpenChangeAdminAsync(then);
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

        await RunAsync(async () =>
        {
            var activate = !Row.IsActive;
            var name = Row.Name;
            await api.SetCommunityActiveAsync(Row.Community.Id, activate);
            IsOpen = false;
            await owner.AfterDialogAsync(activate
                ? $"{name} está activa otra vez: ya pueden entrar y sincronizar."
                : $"{name} quedó desactivada: nadie de ella puede entrar ni sincronizar hasta que la active.");
        });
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
        AdminPin = Password = NewPin = NewPinConfirmation = "";
        PreviousDeactivate = true;
        _afterPin = null;
        CandidatesStatus = "";
    }

    private static bool IsOffline(Exception ex) => ex is HttpRequestException or TaskCanceledException;
}
