using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Una fila de la tabla de comunidades: nombre y ubicación, administrador (nombre y teléfono),
/// cuántos usuarios tiene y si está activa. Los comandos del menú de 3 puntos van aquí porque el
/// menú se abre fuera de la tabla.
/// </summary>
public partial class CommunityRowViewModel(CommunitySummary community, CommunitiesViewModel owner)
{
    public CommunitySummary Community { get; } = community;

    public string Name => Community.Name;

    /// <summary>Municipio y zona (o localidad si no hay zona).</summary>
    public string Location
    {
        get
        {
            var place = string.IsNullOrWhiteSpace(Community.Zone) ? Community.Locality : Community.Zone;
            return string.Join(" · ", new[] { Community.Municipality, place }.Where(p => !string.IsNullOrWhiteSpace(p)));
        }
    }

    public bool HasAdmin => Community.Admin is not null;

    public string AdminName => Community.Admin?.Name ?? "Sin administrador";

    public string AdminDetail => Community.Admin switch
    {
        null => "Use el menú para asignar uno",
        { Status: "pending" } => "Pendiente de activar su cuenta",
        { Phone: { Length: > 0 } phone } => FormatPhone(phone),
        { Email: var email } => email,
    };

    public string AdminInitials => Community.Admin is null ? "?" : Initial.Of(Community.Admin.Name);

    public int UsersCount => Community.UsersCount;

    public bool IsActive => Community.IsActive;

    public string StatusLabel => IsActive ? "Activo" : "Inactivo";

    public string ToggleLabel => IsActive ? "Desactivar comunidad" : "Activar comunidad";

    /// <summary>Todo lo que encuentra el buscador: nombre, ubicación y administrador.</summary>
    public string SearchText => string.Join(' ', Community.Name, Community.State, Community.Municipality, Community.Zone,
        Community.Locality, Community.Admin?.Name, Community.Admin?.Phone, Community.Admin?.Email);

    [RelayCommand]
    private void ChangeAdmin() => owner.OpenChangeAdmin(this);

    [RelayCommand]
    private void Invite() => owner.OpenInvite(this);

    [RelayCommand]
    private void ToggleActive() => owner.OpenToggleActive(this);

    public static string FormatPhone(string phone)
        => phone.Length == 10 ? $"{phone[..3]} {phone[3..6]} {phone[6..]}" : phone;
}
