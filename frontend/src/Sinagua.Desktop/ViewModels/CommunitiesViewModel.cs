using System;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Superadministrador: lista de comunidades y alta de una nueva con su primer administrador.
/// Requiere conexión (no hay datos de comunidad en el equipo del superadministrador).
/// </summary>
public partial class CommunitiesViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _state = "Guanajuato";
    [ObservableProperty] private string _municipality = "";
    [ObservableProperty] private string _locality = "";
    [ObservableProperty] private string _contactPhone = "";
    [ObservableProperty] private string _contactEmail = "";

    [ObservableProperty] private string _adminGivenNames = "";
    [ObservableProperty] private string _adminPaternalSurname = "";
    [ObservableProperty] private string _adminMaternalSurname = "";
    [ObservableProperty] private string _adminPhone = "";
    [ObservableProperty] private string _adminAddress = "";
    [ObservableProperty] private string _adminEmail = "";
    [ObservableProperty] private string _adminPassword = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty] private bool _messageIsError;

    /// <summary>Confirmación sobre la tabla.</summary>
    [ObservableProperty] private string? _notice;

    [ObservableProperty] private bool _isFormOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private bool _isBusy;

    [ObservableProperty] private string _listStatus = "Cargando comunidades…";

    public CommunitiesViewModel(ISinaguaApi api)
    {
        _api = api;
        _ = RefreshAsync();
    }

    public ObservableCollection<CommunitySummary> Communities { get; } = [];

    public bool HasMessage => Message is not null;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await _api.ListCommunitiesAsync();
            Communities.Clear();
            foreach (var community in list)
            {
                Communities.Add(community);
            }
            ListStatus = list.Count == 1 ? "1 comunidad" : $"{list.Count} comunidades";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: la gestión de comunidades requiere internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void New()
    {
        Clear();
        Message = null;
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Message = null;
    }

    private bool CanCreate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        var error = Validate(out var admin);
        if (error is not null)
        {
            Show(error, isError: true);
            FormAlertViewModel.Current.ShowError(error);
            return;
        }

        IsBusy = true;
        try
        {
            var created = await _api.CreateCommunityAsync(new CreateCommunityRequest(
                Registration.Clean(Name), Registration.Clean(State), Registration.Clean(Municipality),
                Registration.Clean(Locality), Registration.NormalizePhone(ContactPhone),
                string.IsNullOrWhiteSpace(ContactEmail) ? null : ContactEmail.Trim(),
                new NewAdminRequest(admin.GivenNames, admin.PaternalSurname, admin.MaternalSurname,
                    admin.Phone, admin.Address, AdminEmail.Trim().ToLowerInvariant(), AdminPassword)));

            Notice = $"Comunidad «{created.Name}» registrada. Su administrador ya puede iniciar sesión con {AdminEmail.Trim().ToLowerInvariant()}.";
            CloseForm();
            Clear();
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Show("Sin conexión: para registrar una comunidad se necesita internet.", isError: true);
        }
        catch (ApiException ex)
        {
            Show(ex.Describe(), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string? Validate(out PersonForm admin)
    {
        admin = Registration.Normalize(new PersonForm(AdminGivenNames, AdminPaternalSurname, AdminMaternalSurname, AdminPhone, AdminAddress));

        if (Registration.Clean(Name).Length == 0) return "El nombre de la comunidad es obligatorio.";
        if (Registration.Clean(State).Length == 0) return "El estado es obligatorio.";
        if (Registration.Clean(Municipality).Length == 0) return "El municipio es obligatorio.";
        if (Registration.Clean(Locality).Length < 3) return "La localidad o dirección es obligatoria.";
        var phone = Registration.NormalizePhone(ContactPhone);
        if (phone.Length == 0) return "El teléfono de contacto es obligatorio.";
        if (phone.Length != Registration.PhoneDigits) return "El teléfono de contacto debe tener 10 dígitos.";
        if (!string.IsNullOrWhiteSpace(ContactEmail) && !Registration.IsEmail(ContactEmail.Trim())) return "El correo de contacto no es válido.";

        var personError = Registration.Validate(admin);
        if (personError is not null) return "Administrador: " + personError;
        if (!Registration.IsEmail(AdminEmail.Trim().ToLowerInvariant())) return "Administrador: el correo no es válido.";
        if (AdminPassword.Length < UserDirectory.MinPasswordLength) return "Administrador: la contraseña debe tener al menos 10 caracteres.";

        return null;
    }

    private void Show(string message, bool isError)
    {
        Message = message;
        MessageIsError = isError;
    }

    private void Clear()
    {
        Name = Municipality = Locality = ContactPhone = ContactEmail = "";
        State = "Guanajuato";
        AdminGivenNames = AdminPaternalSurname = AdminMaternalSurname = AdminPhone = AdminAddress = AdminEmail = AdminPassword = "";
    }
}
