using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Padron;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Una fila: a qué cobrador, hasta cuánto, para qué, en qué quedó y quién la dio.</summary>
public class AutorizacionRowViewModel(AutorizacionInfo a)
{
    public AutorizacionInfo Info { get; } = a;

    public string Cobrador => a.Cobrador ?? "";

    public string Monto => "Hasta " + PadronDirectory.Money(a.MaxAmountCents);

    public string Motivo => string.IsNullOrWhiteSpace(a.Motivo) ? "Sin motivo" : a.Motivo!;

    public string EstadoLabel => a.Estado switch
    {
        "vigente" => "Vigente",
        "usada" => "Usada",
        "vencida" => "Vencida",
        _ => "Anulada",
    };

    public bool IsVigente => a.Estado == "vigente";

    public bool IsUsada => a.Estado == "usada";

    public string Detalle => a.Estado switch
    {
        "vigente" => $"Vence a las {a.ExpiresAt.ToLocalTime():HH:mm}",
        "usada" when a.UsedAmountCents is { } used => $"Gasto de {PadronDirectory.Money(used)} · {a.UsedAt?.ToLocalTime():dd/MM HH:mm}",
        _ => $"Generada el {a.CreatedAt?.ToLocalTime():dd/MM HH:mm}",
    };

    public string AutorizadoPor => a.AutorizadoPor is { } who ? "Dio: " + who : "";
}

/// <summary>
/// Administrador: genera códigos de un solo uso para que un cobrador registre una salida que pasa
/// el tope. El código se ve una sola vez: se dicta por teléfono o se manda por WhatsApp. Requiere
/// internet (el código lo valida el servidor).
/// </summary>
public partial class AutorizacionesViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;

    [ObservableProperty] private bool _isFormOpen;
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _listStatus = "Cargando…";
    [ObservableProperty] private string _topeLabel = "";

    [ObservableProperty] private CobradorOption? _formCobrador;
    [ObservableProperty] private string _formMonto = "";
    [ObservableProperty] private string _formMotivo = "";

    /// <summary>El código recién generado (se muestra en grande para dictarlo).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCode), nameof(IsAsking))]
    private AutorizacionInfo? _generated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    private bool _isBusy;

    public AutorizacionesViewModel(ISinaguaApi api)
    {
        _api = api;
        _ = RefreshAsync();
    }

    public ObservableCollection<AutorizacionRowViewModel> Rows { get; } = [];

    public ObservableCollection<CobradorOption> Cobradores { get; } = [];

    public bool HasCode => Generated is not null;

    public bool IsAsking => Generated is null;

    public bool HasError => Error is not null;

    public string CodeText => Generated?.Codigo is { Length: 6 } c ? $"{c[..3]} {c[3..]}" : "";

    public string CodeHelp => Generated is { } g
        ? $"Díctelo por teléfono o mándelo por WhatsApp a {g.Cobrador}. Sirve una sola vez, hasta {PadronDirectory.Money(g.MaxAmountCents)}, y vence a las {g.ExpiresAt.ToLocalTime():HH:mm}."
        : "";

    partial void OnGeneratedChanged(AutorizacionInfo? value)
    {
        OnPropertyChanged(nameof(CodeText));
        OnPropertyChanged(nameof(CodeHelp));
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var data = await _api.GetAutorizacionesAsync();
            TopeLabel = data.TopeEgresoCents is { } t
                ? $"Tope sin autorización: {PadronDirectory.Money(t)} (se cambia en Cuotas y paquetes › Cómo se cobra)"
                : "Sin tope: los cobradores no necesitan código. Póngalo en Cuotas y paquetes › Cómo se cobra.";
            Cobradores.Clear();
            foreach (var c in data.Cobradores)
            {
                Cobradores.Add(c);
            }
            Rows.Clear();
            foreach (var a in data.Autorizaciones)
            {
                Rows.Add(new AutorizacionRowViewModel(a));
            }
            ListStatus = Rows.Count == 0 ? "Todavía no hay autorizaciones en los últimos 30 días." : $"{Rows.Count} en los últimos 30 días";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: las autorizaciones necesitan internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void New()
    {
        Generated = null;
        Error = null;
        FormCobrador = Cobradores.Count == 1 ? Cobradores[0] : null;
        FormMonto = FormMotivo = "";
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Generated = null;
    }

    private bool CanGenerate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private async Task GenerateAsync()
    {
        var check = FormCheck.New()
            .When(FormCobrador is null, "FormCobrador", "Elija al cobrador")
            .Money(FormMonto, "FormMonto", "Escriba hasta cuánto autoriza");
        if (check.Warn())
        {
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var cents = CuotasDirectory.ParseMoney(FormMonto)!.Value;
            Generated = await _api.CreateAutorizacionAsync(new CreateAutorizacionRequest(FormCobrador!.Id, cents,
                string.IsNullOrWhiteSpace(FormMotivo) ? null : FormMotivo.Trim()));
            Notice = $"Código para {Generated.Cobrador} generado. Queda en la bitácora que usted lo autorizó.";
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Sin conexión: para generar un código se necesita internet.";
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
