using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

public class UserRowViewModel(UserRow row)
{
    public LocalUser User { get; } = row.User;

    public UserSyncState State { get; } = row.State;

    public string Name => User.Name;

    public string Email => User.Email;

    public string Phone => User.Phone;

    public string RoleLabel => RoleNames.Label(User.Role);

    public string StatusLabel => (User.IsActive ? "Activo" : "Inactivo") + State switch
    {
        UserSyncState.Pending => " · pendiente",
        UserSyncState.Rejected => " · no aceptado",
        _ => "",
    };

    public string? Message { get; } = row.Message;

    public string Initials => Initial.Of(User.Name);

    public string ActiveLabel => User.IsPending ? "Por activar" : User.IsActive ? "Activo" : "Inactivo";

    public bool IsPending => State == UserSyncState.Pending;

    public bool IsRejected => State == UserSyncState.Rejected;
}

public static class RoleNames
{
    public static string Label(string role) => role switch
    {
        Panels.Admin => "Administrador",
        Panels.Cobrador => "Cobrador",
        "habitante" => "Habitante",
        _ => role,
    };
}

public record RoleOption(string Value, string Label);

/// <summary>Gestión de usuarios (CDU25 a 28). Trabaja sobre SQLite; la sincronización corre aparte.</summary>
public partial class UsersViewModel : ViewModelBase
{
    private readonly UserDirectory _directory;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty]
    private string _pageLabel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(FormTitle), nameof(FormSubtitle), nameof(ToggleActiveLabel), nameof(CanDiscard), nameof(SelectedMessage), nameof(SelectedIsRejected))]
    [NotifyCanExecuteChangedFor(nameof(ToggleActiveCommand), nameof(DiscardCommand))]
    private UserRowViewModel? _selected;

    [ObservableProperty]
    private string _formGivenNames = "";

    [ObservableProperty]
    private string _formPaternalSurname = "";

    [ObservableProperty]
    private string _formMaternalSurname = "";

    [ObservableProperty]
    private string _formPhone = "";

    [ObservableProperty]
    private string _formAddress = "";

    [ObservableProperty]
    private string _formEmail = "";

    [ObservableProperty]
    private RoleOption _formRole;

    [ObservableProperty]
    private string _formPassword = "";

    /// <summary>Error del formulario (se muestra dentro del panel).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    /// <summary>Confirmación sobre la tabla (ej. "Usuario registrado").</summary>
    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    private bool _isFormOpen;

    private bool _refreshing;

    [ObservableProperty]
    private bool _messageIsError;

    public UsersViewModel(UserDirectory directory, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        _directory = directory;
        _session = session;
        _connection = connection;
        _formRole = Roles[1];
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<UserRowViewModel> Rows { get; } = [];

    public RoleOption[] Roles { get; } = [.. Array.ConvertAll([.. UserDirectory.AssignableRoles], r => new RoleOption(r, RoleNames.Label(r)))];

    public bool IsEditing => Selected is not null;

    public string FormTitle => IsEditing ? "Editar usuario" : "Nuevo usuario";

    public string FormSubtitle => IsEditing ? "Cambia sus datos, su rol o su contraseña." : "Los campos con * son obligatorios.";

    public string PasswordHint => "Nueva contraseña (opcional)";

    /// <summary>Al dar de alta no se pone contraseña: la persona activa su cuenta con el PIN del correo.</summary>
    public string NewUserHint => "Le llegará un correo con un PIN para activar su cuenta. Ahí pone su contraseña y su foto. Después le llega otro PIN para entrar en la app del celular.";

    public string ToggleActiveLabel => Selected?.User.IsActive == true ? "Desactivar" : "Activar";

    public bool CanDiscard => Selected?.State == UserSyncState.Rejected && Selected.User.ServerUpdatedAt is null;

    public string? SelectedMessage => Selected?.Message;

    public bool SelectedIsRejected => Selected?.IsRejected == true;

    public bool HasMessage => Message is not null;

    partial void OnSelectedChanged(UserRowViewModel? value)
    {
        OnPropertyChanged(nameof(PasswordHint));
        if (value is null)
        {
            return;
        }

        // Clic en una fila: se abre el panel para editarla (no al refrescar la lista).
        if (!_refreshing)
        {
            Message = null;
            IsFormOpen = true;
        }

        FormGivenNames = value.User.GivenNames;
        FormPaternalSurname = value.User.PaternalSurname;
        FormMaternalSurname = value.User.MaternalSurname ?? "";
        FormPhone = value.User.Phone;
        FormAddress = value.User.Address;
        FormEmail = value.User.Email;
        FormRole = Array.Find(Roles, r => r.Value == value.User.Role) ?? Roles[1];
        FormPassword = "";
    }

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var selectedId = Selected?.User.Id;
        var result = await _directory.ListAsync(_session, Search, Page);
        _refreshing = true;

        Rows.Clear();
        foreach (var row in result.Rows)
        {
            Rows.Add(new UserRowViewModel(row));
        }

        Page = result.Page;
        TotalPages = result.TotalPages;
        PageLabel = $"Página {result.Page} de {result.TotalPages} · {result.Total} usuarios";

        if (selectedId is not null)
        {
            var again = System.Linq.Enumerable.FirstOrDefault(Rows, r => r.User.Id == selectedId);
            if (again is not null)
            {
                Selected = again;
            }
        }
        _refreshing = false;
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        FormGivenNames = "";
        FormPaternalSurname = "";
        FormMaternalSurname = "";
        FormPhone = "";
        FormAddress = "";
        FormEmail = "";
        FormRole = Roles[1];
        FormPassword = "";
        Message = null;
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Selected = null;
        Message = null;
        FormPassword = "";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var check = FormCheck.New()
            .Text(FormGivenNames, "FormGivenNames", "Escriba el nombre o nombres.")
            .Text(FormPaternalSurname, "FormPaternalSurname", "Escriba el apellido paterno.")
            .Phone(FormPhone, "FormPhone", true, "Escriba el teléfono (10 dígitos).", "El teléfono debe tener 10 dígitos.")
            .When(FormRole is null, "FormRole", "Elija el rol.")
            .Text(FormAddress, "FormAddress", "Escriba la dirección.")
            .When(string.IsNullOrWhiteSpace(FormEmail) || !Sinagua.Core.Users.Registration.IsEmail(FormEmail.Trim()), "FormEmail",
                string.IsNullOrWhiteSpace(FormEmail) ? "Escriba el correo con el que va a entrar." : "Revise el correo: debe ser como nombre@correo.com.")
            .When(!string.IsNullOrEmpty(FormPassword) && FormPassword.Length < Sinagua.Core.Users.UserDirectory.MinPasswordLength, "FormPassword",
                $"La contraseña debe tener al menos {Sinagua.Core.Users.UserDirectory.MinPasswordLength} caracteres.");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        var person = new PersonForm(FormGivenNames, FormPaternalSurname, FormMaternalSurname, FormPhone, FormAddress);
        var result = Selected is null
            ? await _directory.CreateAsync(_session, person, FormEmail, FormRole.Value)
            : await _directory.UpdateAsync(_session, Selected.User.Id, person, FormEmail, FormRole.Value, FormPassword);

        await AfterChangeAsync(result, Selected is null ? "Usuario registrado. Le llegará un correo para activar su cuenta." : "Cambios guardados.");
    }

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ToggleActiveAsync()
    {
        var activate = !Selected!.User.IsActive;
        var result = await _directory.SetActiveAsync(_session, Selected.User.Id, activate);
        await AfterChangeAsync(result, activate ? "Usuario activado." : "Usuario desactivado. Ya no podrá entrar al sistema.");
    }

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private async Task DiscardAsync()
    {
        var result = await _directory.DiscardRejectedAsync(_session, Selected!.User.Id);
        await AfterChangeAsync(result, "Alta rechazada descartada.");
    }

    private bool CanGoBack() => Page > 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private async Task PreviousPageAsync()
    {
        Page--;
        await RefreshAsync();
    }

    private bool CanGoForward() => Page < TotalPages;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private async Task NextPageAsync()
    {
        Page++;
        await RefreshAsync();
    }

    private async Task AfterChangeAsync(UserResult result, string success)
    {
        if (!result.Success)
        {
            Message = result.Error;
            MessageIsError = true;
            return;
        }

        Notice = _connection.IsOnline ? success : success + " Se enviará cuando haya internet.";
        CloseForm();
        await RefreshAsync();
        await _connection.RefreshPendingAsync();

        if (_connection.IsOnline)
        {
            _ = _connection.SyncNowCommand.ExecuteAsync(null);
        }
    }
}
