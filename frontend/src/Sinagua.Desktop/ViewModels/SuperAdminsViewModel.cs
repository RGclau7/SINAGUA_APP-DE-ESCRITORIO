using System;
using System.Collections.ObjectModel;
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
/// Superadministrador: quiénes más administran SINAGUA y alta de otro superadministrador.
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
        FormName = FormEmail = FormPin = "";
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        FormPin = "";
    }

    private bool CanSend() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var check = FormCheck.New()
            .When(FormName.Trim().Length < 3, "FormName", "Escriba el nombre completo")
            .When(!Registration.IsEmail(FormEmail.Trim()), "FormEmail", "Escriba un correo válido")
            .Text(FormPin, "FormPin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var nuevo = await _api.InviteSuperAdminAsync(new InviteSuperAdminRequest(FormName.Trim(), FormEmail.Trim().ToLowerInvariant(), FormPin.Trim()));
            IsFormOpen = false;
            FormPin = "";
            Notice = $"Listo. A {nuevo.Email} le llegó un PIN para activar su cuenta de superadministrador. Queda en la bitácora que usted lo dio de alta.";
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
