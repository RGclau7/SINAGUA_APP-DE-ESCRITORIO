using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Un dato del perfil (etiqueta y valor).</summary>
public record ProfileField(string Label, string Value);

/// <summary>
/// Mi perfil: la foto que la persona subió al activar su cuenta y sus datos. Solo lectura; los
/// datos los corrige quien la dio de alta. Sin internet se ve lo que se sabe de la sesión.
/// </summary>
public partial class ProfileViewModel : ViewModelBase
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-MX");
    private readonly ISinaguaApi _api;
    private readonly UserSession _session;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    private Bitmap? _photo;

    [ObservableProperty] private string _name;

    [ObservableProperty] private IReadOnlyList<ProfileField> _fields = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string? _notice;

    [ObservableProperty] private bool _isLoading = true;

    public ProfileViewModel(ISinaguaApi api, UserSession session)
    {
        _api = api;
        _session = session;
        _name = session.Name;
        Fields = FromSession(session);
        _ = RefreshAsync();
    }

    /// <summary>Avisa cuando llega la foto (para ponerla también abajo del menú).</summary>
    public event EventHandler<Bitmap>? PhotoLoaded;

    public bool HasPhoto => Photo is not null;

    public bool HasNotice => Notice is not null;

    public string Initials => Initial.Of(Name);

    public string RoleLabel => RoleName(_session.Panel);

    public string HelpText => _session.Panel == Panels.SuperAdmin
        ? "Estos datos no se pueden editar aquí."
        : "Estos datos no se pueden editar aquí. Si algo está mal, pídale a quien le dio de alta que lo corrija.";

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsLoading = true;
        try
        {
            var p = await _api.GetPerfilAsync();
            Name = p.Name;
            OnPropertyChanged(nameof(Initials));
            Fields = Build(p);
            Notice = null;
            if (p.TieneFoto)
            {
                await LoadPhotoAsync();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Notice = "Sin conexión: la foto y algunos datos se ven cuando haya internet.";
        }
        catch (ApiException ex)
        {
            Notice = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadPhotoAsync()
    {
        try
        {
            var bytes = await _api.DownloadFotoPerfilAsync();
            using var stream = new MemoryStream(bytes);
            Photo = new Bitmap(stream);
            PhotoLoaded?.Invoke(this, Photo);
        }
        catch (Exception)
        {
            Photo = null; // se quedan las iniciales
        }
    }

    private static List<ProfileField> FromSession(UserSession s)
    {
        var list = new List<ProfileField> { new("Correo", s.Email), new("Rol", RoleName(s.Panel)) };
        if (s.CommunityName is { } c)
        {
            list.Add(new("Comunidad", c));
        }
        return list;
    }

    private List<ProfileField> Build(PerfilInfo p)
    {
        var list = new List<ProfileField>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                list.Add(new(label, value.Trim()));
            }
        }

        Add("Nombre(s)", p.GivenNames);
        Add("Apellido paterno", p.PaternalSurname);
        Add("Apellido materno", p.MaternalSurname);
        Add("Correo", p.Email);
        Add("Teléfono", p.Phone);
        Add("Domicilio", p.Address);
        Add("Rol", RoleName(p.Role ?? _session.Panel));
        Add("Comunidad", p.Community);
        Add("Cuenta activa desde", p.ActivatedAt?.ToLocalTime().ToString("d 'de' MMMM 'de' yyyy", Es));
        Add("Última entrada", p.LastLoginAt?.ToLocalTime().ToString("d 'de' MMMM 'de' yyyy, HH:mm", Es));
        return list;
    }

    private static string RoleName(string panel) => panel switch
    {
        Panels.SuperAdmin => "Superadministrador",
        Panels.Admin => "Administrador",
        Panels.Cobrador => "Cobrador",
        _ => panel,
    };
}
