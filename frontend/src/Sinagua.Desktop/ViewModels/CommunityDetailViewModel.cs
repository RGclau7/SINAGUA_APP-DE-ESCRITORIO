using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Superadministrador: detalle de una comunidad (se abre al darle clic en la tabla). Muestra sus
/// datos, su administrador, cuántas personas y familias tiene y sus estadísticas.
/// Los reportes que mandan las familias desde la app no se ven aquí: son del comité.
/// </summary>
public partial class CommunityDetailViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private readonly CommunitiesViewModel _owner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(Name), nameof(Location), nameof(IsActive), nameof(StatusLabel),
        nameof(StateText), nameof(MunicipalityText), nameof(ZoneText), nameof(LocalityText), nameof(PhoneText), nameof(EmailText),
        nameof(CreatedText), nameof(HasAdmin), nameof(AdminName), nameof(AdminDetail), nameof(AdminInitials),
        nameof(UsersCount), nameof(FamiliasCount), nameof(PeopleText))]
    private CommunityDetail? _detail;

    [ObservableProperty] private string? _status;

    /// <summary>Confirmación después de un cambio (cambiar administrador, alta, activar).</summary>
    [ObservableProperty] private string? _notice;

    [ObservableProperty] private bool _isLoading;

    public CommunityDetailViewModel(ISinaguaApi api, CommunitiesViewModel owner, CommunityRowViewModel row)
    {
        _api = api;
        _owner = owner;
        Row = row;
        Stats = new CommunityStatsViewModel(api, () => CommunityId, () => Name);
    }

    /// <summary>La fila de la tabla; sirve para los mismos botones del menú (cambiar administrador, etc.).</summary>
    public CommunityRowViewModel Row { get; private set; }

    /// <summary>Estadísticas: dinero, familias y cobradores en números y gráficas.</summary>
    public CommunityStatsViewModel Stats { get; }

    public Guid CommunityId => Row.Community.Id;

    public bool HasDetail => Detail is not null;

    public string Name => Detail?.Name ?? Row.Name;

    public string Location => Row.Location;

    public bool IsActive => Detail?.IsActive ?? Row.IsActive;

    public string StatusLabel => IsActive ? "Activa" : "Inactiva";

    public string StateText => Text(Detail?.State);

    public string MunicipalityText => Text(Detail?.Municipality);

    public string ZoneText => Text(Detail?.Zone);

    public string LocalityText => Text(Detail?.Locality);

    public string PhoneText => Detail?.ContactPhone is { Length: > 0 } p ? CommunityRowViewModel.FormatPhone(p) : "—";

    public string EmailText => Text(Detail?.ContactEmail);

    public string CreatedText => Detail?.CreatedAt is { } d ? FormatDate(d) : "—";

    public bool HasAdmin => Detail?.Admin is not null;

    public string AdminName => Detail?.Admin?.Name ?? "Sin administrador";

    public string AdminDetail => Detail?.Admin switch
    {
        null => "Use «Cambiar administrador» para asignar uno",
        { Status: "pending" } a => $"{a.Email} · pendiente de activar su cuenta",
        { Phone: { Length: > 0 } phone } a => $"{CommunityRowViewModel.FormatPhone(phone)} · {a.Email}",
        { Email: var email } => email,
    };

    public string AdminInitials => Detail?.Admin is { } a ? Initial.Of(a.Name) : "?";

    public int UsersCount => Detail?.UsersCount ?? Row.UsersCount;

    public int FamiliasCount => Detail?.FamiliasCount ?? 0;

    /// <summary>Ej.: "1 administrador · 2 cobradores · 1 pendiente de activar".</summary>
    public string PeopleText
    {
        get
        {
            if (Detail?.People is not { } p) return "";
            var parts = new[]
            {
                Plural(p.Administradores, "administrador", "administradores"),
                Plural(p.Cobradores, "cobrador", "cobradores"),
                p.Pendientes > 0 ? Plural(p.Pendientes, "pendiente de activar", "pendientes de activar") : null,
                p.Inactivos > 0 ? Plural(p.Inactivos, "desactivado", "desactivados") : null,
            };
            return string.Join(" · ", parts.Where(x => x is not null));
        }
    }

    /// <summary>Carga los datos y las estadísticas; se llama al abrir y con el botón de actualizar.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        Status = null;
        try
        {
            Detail = await _api.GetCommunityAsync(CommunityId);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Status = "Sin conexión: para ver el detalle de la comunidad se necesita internet.";
        }
        catch (ApiException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
        await Stats.LoadAsync();
    }

    [RelayCommand]
    private void Back() => _owner.CloseDetail();

    [RelayCommand]
    private void ChangeAdmin() => _owner.OpenChangeAdmin(Row);

    [RelayCommand]
    private void Invite() => _owner.OpenInvite(Row);

    [RelayCommand]
    private void ToggleActive() => _owner.OpenToggleActive(Row);

    /// <summary>Después de un cambio en la ventana emergente: la fila nueva y los datos al día.</summary>
    internal async Task ReloadAsync(CommunityRowViewModel? row)
    {
        if (row is not null)
        {
            Row = row;
            OnPropertyChanged(nameof(Row));
        }
        await LoadAsync();
    }

    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    internal static string FormatDate(DateTimeOffset date)
        => date.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
