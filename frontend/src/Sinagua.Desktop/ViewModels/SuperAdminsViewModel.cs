using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Una fila: nombre, correo y si ya activó su cuenta.</summary>
public class SuperAdminRowViewModel(SuperAdminInfo s)
{
    public SuperAdminInfo Info { get; } = s;

    public string Name => s.IsMe ? $"{s.Name} (usted)" : s.Name;

    public string Email => s.Email;

    public string Phone => s.Phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "";

    public bool HasPhone => Phone != "";

    public string EstadoLabel => s.Status switch
    {
        "active" => "Activo",
        "pending" => "Falta activar",
        _ => "Desactivado",
    };

    public bool IsActive => s.Status == "active";

    public bool IsPending => s.Status == "pending";
}

/// <summary>
/// Superadministrador: quiénes más administran SINAGUA, alta de otro superadministrador y
/// corrección de datos (los propios o los de otro; al darle clic a una fila).
/// El alta pide el PIN de seguridad de quien la hace, porque da acceso a todas las comunidades;
/// a la persona nueva le llega un PIN por correo para activar su cuenta (igual que a un administrador).
/// Requiere conexión.
/// </summary>
public partial class SuperAdminsViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;

    [ObservableProperty] private bool _isFormOpen;
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _listStatus = "Cargando…";

    [ObservableProperty] private string _formName = "";
    [ObservableProperty] private string _formEmail = "";
    [ObservableProperty] private string _formPin = "";
    [ObservableProperty] private string _formPhone = "";

    /// <summary>A quién se le están corrigiendo los datos; null si se da de alta a alguien nuevo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsAdding), nameof(FormTitle), nameof(SendLabel), nameof(FormIntro))]
    private SuperAdminInfo? _editing;

    /// <summary>Fila elegida en la lista: abre la corrección de sus datos y se vuelve a limpiar.</summary>
    [ObservableProperty] private SuperAdminRowViewModel? _selectedRow;

    public bool IsEditing => Editing is not null;

    public bool IsAdding => Editing is null;

    public string FormTitle => Editing is null ? "Agregar superadministrador" : Editing.IsMe ? "Mis datos" : "Datos de " + Editing.Name;

    public string SendLabel => Editing is null ? "Dar de alta" : "Guardar cambios";

    public string FormIntro => Editing is null
        ? "Tendrá los mismos permisos que usted. Le llega un PIN por correo para activar su cuenta con su contraseña y su foto."
        : "Corrija lo que haga falta. El cambio queda en la bitácora con su nombre.";

    partial void OnSelectedRowChanged(SuperAdminRowViewModel? value)
    {
        if (value is null) return;
        Edit(value.Info);
        SelectedRow = null;
    }

    /// <summary>Abre la corrección de datos de un superadministrador (el propio o el de otro).</summary>
    public void Edit(SuperAdminInfo who)
    {
        Error = null;
        Editing = who;
        FormName = who.Name;
        FormEmail = who.Email;
        FormPhone = who.Phone ?? "";
        FormPin = "";
        IsFormOpen = true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isBusy;

    public SuperAdminsViewModel(ISinaguaApi api)
    {
        _api = api;
        _ = RefreshAsync();
    }

    public ObservableCollection<SuperAdminRowViewModel> Rows { get; } = [];

    public bool HasError => Error is not null;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await _api.GetSuperAdminsAsync();
            Rows.Clear();
            foreach (var s in list)
            {
                Rows.Add(new SuperAdminRowViewModel(s));
            }
            ListStatus = Rows.Count == 1 ? "1 superadministrador" : $"{Rows.Count} superadministradores";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: esta lista necesita internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void New()
    {
        Error = null;
        Editing = null;
        FormName = FormEmail = FormPin = FormPhone = "";
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Editing = null;
        FormPin = "";
    }

    private bool CanSend() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var phone = new string(FormPhone.Where(char.IsDigit).ToArray());
        var check = FormCheck.New()
            .When(FormName.Trim().Length < 3, "FormName", "Escriba el nombre completo")
            .When(!Registration.IsEmail(FormEmail.Trim()), "FormEmail", "Escriba un correo válido")
            .When(IsEditing && phone.Length is not (0 or 10), "FormPhone", "El teléfono debe tener 10 dígitos")
            .Text(FormPin, "FormPin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var email = FormEmail.Trim().ToLowerInvariant();
            if (Editing is { } who)
            {
                var saved = await _api.UpdateSuperAdminAsync(who.Id, new UpdateSuperAdminRequest(FormName.Trim(), email, phone == "" ? null : phone, FormPin.Trim()));
                Notice = saved.IsMe ? "Sus datos quedaron guardados." : $"Los datos de {saved.Name} quedaron guardados.";
                if (saved.Status == "pending" && !string.Equals(who.Email, saved.Email, StringComparison.OrdinalIgnoreCase))
                {
                    Notice += $" Le llegó un PIN nuevo a {saved.Email} para activar su cuenta.";
                }
            }
            else
            {
                var nuevo = await _api.InviteSuperAdminAsync(new InviteSuperAdminRequest(FormName.Trim(), email, FormPin.Trim()));
                Notice = $"Listo. A {nuevo.Email} le llegó un PIN para activar su cuenta de superadministrador. Queda en la bitácora que usted lo dio de alta.";
            }
            IsFormOpen = false;
            FormPin = "";
            Editing = null;
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Sin conexión: para dar de alta a un superadministrador se necesita internet.";
        }
        catch (ApiException ex)
        {
            Error = ex.Code == "pin_not_set"
                ? "Primero cree su PIN de seguridad: en Comunidades, botón «Mi PIN»."
                : ex.Describe();
            if (ex.Code is "pin_invalid" or "pin_locked")
            {
                FormPin = "";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
