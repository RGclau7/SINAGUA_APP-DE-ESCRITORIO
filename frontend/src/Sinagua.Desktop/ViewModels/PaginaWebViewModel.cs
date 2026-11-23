using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Comunidad;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Administrador: cómo aparece la comunidad en la página web pública. Decide si se publican sus
/// totales (nunca nombres ni adeudos), pone su pin en el mapa y, si quiere, sube una foto de
/// portada; sin foto, la página muestra un color con las iniciales. Requiere internet.
/// </summary>
public partial class PaginaWebViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private bool _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Iniciales), nameof(Portada))]
    private string _nombre = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EstadoTexto))]
    private bool _publicar;

    [ObservableProperty] private string _ubicacion = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SinFoto), nameof(FotoTexto))]
    private bool _tieneFoto;

    /// <summary>La foto que se acaba de subir desde este equipo (para verla aquí).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private Avalonia.Media.Imaging.Bitmap? _preview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLink))]
    private string? _enlace;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty] private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    private string? _status = "Cargando…";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(QuitarFotoCommand))]
    private bool _isBusy;

    private readonly HttpClient _web;

    public PaginaWebViewModel(ISinaguaApi api, HttpMessageHandler? web = null)
    {
        _api = api;
        _web = new HttpClient(web ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        _ = RefreshAsync();
    }

    public bool IsReady => Status is null;

    public bool HasError => Error is not null;

    public bool HasLink => Enlace is not null;

    public bool SinFoto => !TieneFoto;

    public bool HasPreview => Preview is not null && TieneFoto;

    public string Iniciales => PaginaWeb.Iniciales(Nombre);

    /// <summary>El mismo color que pone la página web cuando no hay foto.</summary>
    public IBrush Portada => new SolidColorBrush(HslColor.FromHsl(PaginaWeb.Tono(Nombre), 0.55, 0.36).ToRgb());

    public string EstadoTexto => Publicar
        ? "Publicada: cualquiera puede buscar su comunidad y ver sus totales."
        : "No publicada: su comunidad no aparece en la página web.";

    public string FotoTexto => TieneFoto
        ? "La página muestra la foto que subió."
        : "Sin foto: la página muestra este color con las iniciales de la comunidad.";

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            Apply(await _api.GetPaginaWebAsync());
            Status = null;
            if (TieneFoto && Preview is null)
            {
                await LoadPreviewAsync();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Status = "Sin conexión: la página web se configura con internet.";
        }
        catch (ApiException ex)
        {
            Status = ex.Message;
        }
    }

    private void Apply(PaginaWebInfo info)
    {
        _loading = true;
        Nombre = info.Name;
        Publicar = info.PublicarWeb;
        Ubicacion = PaginaWeb.FormatUbicacion(info.Lat, info.Lng);
        TieneFoto = info.TieneFoto;
        Enlace = info.PaginaWeb;
        _loading = false;
    }

    /// <summary>Trae del servidor la foto ya guardada, para que se vea aquí y no solo las iniciales.</summary>
    private async Task LoadPreviewAsync()
    {
        try
        {
            var bytes = await _api.DownloadFotoComunidadAsync();
            using var stream = new MemoryStream(bytes);
            Preview = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch (Exception)
        {
            // Sin la foto a la mano se queda el color con las iniciales; la foto sigue guardada.
            Preview = null;
        }
    }

    private bool CanSave() => !IsBusy;

    /// <summary>Guarda si se publica y la ubicación.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        Notice = null;
        double? lat, lng;
        if (PaginaWeb.EsEnlaceCorto(Ubicacion))
        {
            // Enlace corto de "Compartir": se abre para ver a dónde lleva.
            IsBusy = true;
            Error = null;
            (double Lat, double Lng)? punto = null;
            try
            {
                punto = await PaginaWeb.ResolverEnlaceCortoAsync(_web, Ubicacion);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Error = "Sin conexión: no se pudo abrir el enlace de Google Maps.";
                return;
            }
            finally
            {
                IsBusy = false;
            }
            if (punto is null)
            {
                Error = "Ese enlace de Google Maps no trae la ubicación exacta. En Google Maps mantenga presionado el lugar (o clic derecho en la computadora) y copie las coordenadas que aparecen.";
                return;
            }
            (lat, lng) = (punto.Value.Lat, punto.Value.Lng);
        }
        else if (!PaginaWeb.TryParseUbicacion(Ubicacion, out lat, out lng))
        {
            Error = "No se entiende la ubicación. Pegue el enlace de Google Maps o escriba algo como 21.1561, -100.9312.";
            return;
        }

        await RunAsync(async () =>
        {
            Apply(await _api.UpdatePaginaWebAsync(new PaginaWebUpdate(Publicar, lat, lng)));
            Notice = Publicar
                ? "Guardado. La página web toma los cambios la próxima vez que se actualiza."
                : "Guardado. Su comunidad ya no se publica.";
        });
    }

    partial void OnPublicarChanged(bool value)
    {
        // El interruptor guarda de inmediato, para que no quede a medias.
        if (!_loading && IsReady)
        {
            _ = SaveAsync();
        }
    }

    /// <summary>La vista llama esto con la foto elegida.</summary>
    public async Task UseFotoAsync(string path)
    {
        Notice = null;
        var info = new FileInfo(path);
        if (PaginaWeb.ValidateFoto(path, info.Exists ? info.Length : 0) is { } problem)
        {
            Error = problem;
            return;
        }

        await RunAsync(async () =>
        {
            Apply(await _api.UploadFotoComunidadAsync(path));
            try
            {
                Preview = new Avalonia.Media.Imaging.Bitmap(path);
            }
            catch (Exception)
            {
                Preview = null;
            }
            Notice = "Foto guardada. Aparece en la página web la próxima vez que se actualiza.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task QuitarFotoAsync()
    {
        Notice = null;
        await RunAsync(async () =>
        {
            Apply(await _api.DeleteFotoComunidadAsync());
            Preview = null;
            Notice = "Foto quitada. La página muestra el color con las iniciales.";
        });
    }

    [RelayCommand]
    private void OpenEnlace()
    {
        if (Enlace is not null && Uri.TryCreate(Enlace, UriKind.Absolute, out var uri))
        {
            LegalLinks.Open(uri);
        }
    }

    /// <summary>Abre Google Maps con el nombre de la comunidad para copiar su ubicación.</summary>
    [RelayCommand]
    private void BuscarEnMapa()
        => LegalLinks.Open(new Uri("https://www.google.com/maps/search/" + Uri.EscapeDataString(Nombre)));

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        Error = null;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Sin conexión: para cambiar la página web se necesita internet.";
        }
        catch (ApiException ex)
        {
            Error = ex.Describe();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
