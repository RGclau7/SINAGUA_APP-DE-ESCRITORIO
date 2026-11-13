using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Superadministrador: detalle de una comunidad (se abre al darle clic en la tabla). Muestra sus
/// datos, su administrador, cuántas personas y familias tiene y los reportes que las familias
/// mandan desde la app, con su foto y su conversación. Solo para ver: los contesta el comité.
/// </summary>
public partial class CommunityDetailViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private readonly CommunitiesViewModel _owner;
    private int _reporteLoad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(Name), nameof(Location), nameof(IsActive), nameof(StatusLabel),
        nameof(StateText), nameof(MunicipalityText), nameof(ZoneText), nameof(LocalityText), nameof(PhoneText), nameof(EmailText),
        nameof(CreatedText), nameof(HasAdmin), nameof(AdminName), nameof(AdminDetail), nameof(AdminInitials),
        nameof(UsersCount), nameof(FamiliasCount), nameof(PeopleText), nameof(ReportesTotal), nameof(ReportesRecibidos),
        nameof(ReportesEnRevision), nameof(ReportesResueltos), nameof(ReportesTotalText), nameof(ReportesRecibidosText),
        nameof(ReportesEnRevisionText), nameof(ReportesResueltosText))]
    private CommunityDetail? _detail;

    [ObservableProperty] private string? _status;

    /// <summary>Confirmación después de un cambio (cambiar administrador, alta, activar).</summary>
    [ObservableProperty] private string? _notice;

    [ObservableProperty] private bool _isLoading;

    /// <summary>"todos", "pendientes" o "resueltos".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterPending), nameof(IsFilterSolved))]
    private string _filter = "todos";

    [ObservableProperty] private string _reportesStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(SelectedHasFoto))]
    private ReporteRowViewModel? _selected;

    [ObservableProperty] private string _mensajesStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFoto))]
    private Bitmap? _foto;

    [ObservableProperty] private string? _fotoStatus;

    private byte[]? _fotoBytes;

    /// <summary>"estadisticas" o "reportes".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTabStats), nameof(IsTabReportes))]
    private string _tab = "estadisticas";

    public CommunityDetailViewModel(ISinaguaApi api, CommunitiesViewModel owner, CommunityRowViewModel row)
    {
        _api = api;
        _owner = owner;
        Row = row;
        Stats = new CommunityStatsViewModel(api, () => CommunityId, () => Name);
    }

    /// <summary>Pestaña de estadísticas: dinero, familias, cobradores y reportes en números.</summary>
    public CommunityStatsViewModel Stats { get; }

    public bool IsTabStats { get => Tab == "estadisticas"; set { if (value) Tab = "estadisticas"; } }

    public bool IsTabReportes { get => Tab == "reportes"; set { if (value) Tab = "reportes"; } }

    /// <summary>La fila de la tabla; sirve para los mismos botones del menú (cambiar administrador, etc.).</summary>
    public CommunityRowViewModel Row { get; private set; }

    public Guid CommunityId => Row.Community.Id;

    public ObservableCollection<ReporteRowViewModel> Reportes { get; } = [];

    public ObservableCollection<ReporteMensajeViewModel> Mensajes { get; } = [];

    public bool HasDetail => Detail is not null;

    public bool HasReportes => Reportes.Count > 0;

    public bool HasSelected => Selected is not null;

    public bool SelectedHasFoto => Selected?.TieneFoto == true;

    public bool HasMensajes => Mensajes.Count > 0;

    public bool HasFoto => Foto is not null;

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

    public int ReportesTotal => Detail?.Reportes?.Total ?? 0;

    public int ReportesRecibidos => Detail?.Reportes?.Recibidos ?? 0;

    public int ReportesEnRevision => Detail?.Reportes?.EnRevision ?? 0;

    public int ReportesResueltos => Detail?.Reportes?.Resueltos ?? 0;

    public string ReportesTotalText => ReportesTotal == 1 ? "1 en total" : $"{ReportesTotal} en total";

    public string ReportesRecibidosText => $"{ReportesRecibidos} sin atender";

    public string ReportesEnRevisionText => $"{ReportesEnRevision} en revisión";

    public string ReportesResueltosText => ReportesResueltos == 1 ? "1 resuelto" : $"{ReportesResueltos} resueltos";

    public bool IsFilterAll { get => Filter == "todos"; set { if (value) Filter = "todos"; } }

    public bool IsFilterPending { get => Filter == "pendientes"; set { if (value) Filter = "pendientes"; } }

    public bool IsFilterSolved { get => Filter == "resueltos"; set { if (value) Filter = "resueltos"; } }

    partial void OnFilterChanged(string value) => _ = LoadReportesAsync();

    partial void OnSelectedChanged(ReporteRowViewModel? value) => _ = LoadSelectedAsync(value);

    /// <summary>Carga los datos y los reportes; se llama al abrir y con el botón de actualizar.</summary>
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
        await Task.WhenAll(Stats.LoadAsync(), LoadReportesAsync());
    }

    public async Task LoadReportesAsync()
    {
        var keep = Selected?.Reporte.Id;
        ReportesStatus = "Cargando reportes…";
        try
        {
            var list = await _api.ListCommunityReportesAsync(CommunityId, Filter == "todos" ? null : Filter);
            Reportes.Clear();
            foreach (var r in list)
            {
                Reportes.Add(new ReporteRowViewModel(r));
            }
            ReportesStatus = Reportes.Count switch
            {
                0 => Filter switch
                {
                    "pendientes" => "No hay reportes pendientes.",
                    "resueltos" => "Todavía no hay reportes resueltos.",
                    _ => "Las familias de esta comunidad todavía no mandan reportes desde la app.",
                },
                1 => "1 reporte",
                var n => $"{n} reportes",
            };
            Selected = Reportes.FirstOrDefault(r => r.Reporte.Id == keep);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ReportesStatus = "Sin conexión: no se pudieron cargar los reportes.";
        }
        catch (ApiException ex)
        {
            ReportesStatus = ex.Message;
        }
        OnPropertyChanged(nameof(HasReportes));
    }

    /// <summary>Al elegir un reporte: su conversación y su foto.</summary>
    private async Task LoadSelectedAsync(ReporteRowViewModel? row)
    {
        var load = ++_reporteLoad;
        Mensajes.Clear();
        OnPropertyChanged(nameof(HasMensajes));
        Foto = null;
        _fotoBytes = null;
        FotoStatus = null;
        if (row is null)
        {
            MensajesStatus = "";
            return;
        }

        MensajesStatus = "Cargando conversación…";
        try
        {
            var mensajes = await _api.ListCommunityReporteMensajesAsync(CommunityId, row.Reporte.Id);
            if (load != _reporteLoad) return;
            foreach (var m in mensajes)
            {
                Mensajes.Add(new ReporteMensajeViewModel(m));
            }
            MensajesStatus = Mensajes.Count == 0 ? "Nadie ha escrito todavía en este reporte." : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            if (load != _reporteLoad) return;
            MensajesStatus = "No se pudo cargar la conversación.";
        }
        OnPropertyChanged(nameof(HasMensajes));

        if (!row.Reporte.TieneFoto) return;
        FotoStatus = "Cargando foto…";
        try
        {
            var bytes = await _api.DownloadCommunityReporteFotoAsync(CommunityId, row.Reporte.Id);
            if (load != _reporteLoad) return;
            _fotoBytes = bytes;
            try
            {
                using var stream = new MemoryStream(bytes);
                Foto = new Bitmap(stream);
                FotoStatus = null;
            }
            catch (Exception)
            {
                // Por ejemplo, fotos HEIC del iPhone: se abren con el visor del equipo.
                FotoStatus = "Esta foto no se puede mostrar aquí; use «Abrir foto».";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            if (load != _reporteLoad) return;
            FotoStatus = "No se pudo cargar la foto.";
        }
        OpenFotoCommand.NotifyCanExecuteChanged();
    }

    private bool CanOpenFoto() => _fotoBytes is not null;

    /// <summary>Abre la foto en grande con el visor del equipo.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFoto))]
    private void OpenFoto()
    {
        if (_fotoBytes is null || Selected is null) return;
        try
        {
            var ext = _fotoBytes.Length > 3 && _fotoBytes[0] == 0x89 && _fotoBytes[1] == 0x50 ? "png"
                : _fotoBytes.Length > 2 && _fotoBytes[0] == 0xFF && _fotoBytes[1] == 0xD8 ? "jpg"
                : "heic";
            var path = Path.Combine(Path.GetTempPath(), $"sinagua-reporte-{Selected.Reporte.Id:N}.{ext}");
            File.WriteAllBytes(path, _fotoBytes);
            FileOpener.Open(path);
        }
        catch (Exception)
        {
            FotoStatus = "No se pudo abrir la foto en este equipo.";
        }
    }

    [RelayCommand]
    private void CloseReporte() => Selected = null;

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

    internal static string FormatDateTime(DateTimeOffset date)
        => date.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>Un reporte en la lista del detalle de comunidad.</summary>
public class ReporteRowViewModel(ReporteApp reporte)
{
    public ReporteApp Reporte { get; } = reporte;

    public string Tipo => Reporte.TipoTexto;

    public string Descripcion => Reporte.Descripcion;

    public string Familia => Reporte.Familia ?? "Familia";

    public string Domicilio => Reporte.Domicilio ?? "";

    /// <summary>Ej.: "Familia López · Calle 1".</summary>
    public string Quien => string.IsNullOrWhiteSpace(Reporte.Domicilio) ? Familia : $"{Familia} · {Reporte.Domicilio}";

    public string Ubicacion => string.IsNullOrWhiteSpace(Reporte.Ubicacion) ? "—" : Reporte.Ubicacion;

    public bool HasMapa => Reporte.Latitud is not null && Reporte.Longitud is not null;

    public string Coordenadas => HasMapa
        ? string.Create(CultureInfo.InvariantCulture, $"{Reporte.Latitud:0.00000}, {Reporte.Longitud:0.00000}")
        : "";

    public string Fecha => Reporte.CreatedAt is { } d ? CommunityDetailViewModel.FormatDateTime(d) : "";

    public bool TieneFoto => Reporte.TieneFoto;

    public string EstadoLabel => Reporte.Estado switch
    {
        "recibido" => "Sin atender",
        "en_revision" => "En revisión",
        "resuelto" => "Resuelto",
        var e => e,
    };

    public bool IsRecibido => Reporte.Estado == "recibido";

    public bool IsEnRevision => Reporte.Estado == "en_revision";

    public bool IsResuelto => Reporte.Estado == "resuelto";

    /// <summary>Quién lo atendió y cuándo (si ya lo atendieron).</summary>
    public string Atendio => Reporte.RespondidoPor is { Length: > 0 } quien
        ? $"Lo atendió {quien}" + (Reporte.RespondidoAt is { } d ? $" el {CommunityDetailViewModel.FormatDateTime(d)}" : "")
        : "Todavía nadie del comité lo atiende";

    public string UltimoMensaje => Reporte.UltimoMensaje is { } m
        ? (m.Autor == "personal" ? "Comité: " : "Familia: ") + m.Texto
        : "Sin mensajes";
}

/// <summary>Un mensaje de la conversación de un reporte.</summary>
public class ReporteMensajeViewModel(ReporteMensajeApp mensaje)
{
    public ReporteMensajeApp Mensaje { get; } = mensaje;

    public bool IsPersonal => Mensaje.Autor == "personal";

    public string Autor => IsPersonal ? $"{Mensaje.Nombre ?? "Comité"} (comité)" : Mensaje.Nombre ?? "Familia";

    public string Texto => Mensaje.Texto;

    public string Fecha => Mensaje.CreatedAt is { } d ? CommunityDetailViewModel.FormatDateTime(d) : "";
}
