using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Alertas;
using Sinagua.Core.Auth;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public class AlertaViewModel(Alerta alerta)
{
    public Alerta Alerta { get; } = alerta;

    public string Titulo => alerta.Titulo;

    public string Detalle => alerta.Detalle;

    public string Fecha => alerta.Fecha.ToLocalTime().ToString("dd/MM/yyyy");

    public bool IsGrave => alerta.Nivel == AlertaNivel.Grave;

    public bool CanGo => alerta.Destino != AlertaDestino.Sincronizacion;

    public string GoLabel => alerta.Destino switch
    {
        AlertaDestino.Entregas => "Ir a Entregas",
        AlertaDestino.Gastos => "Ir a Salidas",
        _ => "",
    };
}

/// <summary>
/// Alertas (M11): lo que el administrador debe revisar, lo más grave primero. Cada una lleva a la
/// pantalla donde se atiende; desaparece sola cuando se resuelve.
/// </summary>
public partial class AlertasViewModel : ViewModelBase
{
    private readonly AlertasDirectory _alertas;
    private readonly UserSession _session;
    private readonly Action<string>? _go;

    [ObservableProperty]
    private string _resumen = "";

    [ObservableProperty]
    private string? _emptyMessage;

    public AlertasViewModel(AlertasDirectory alertas, UserSession session, SyncService sync, Action<string>? go = null)
    {
        _alertas = alertas;
        _session = session;
        _go = go;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<AlertaViewModel> Rows { get; } = [];

    public async Task RefreshAsync()
    {
        var alertas = await _alertas.ListAsync(_session);
        Rows.Clear();
        foreach (var a in alertas)
        {
            Rows.Add(new AlertaViewModel(a));
        }

        var graves = alertas.Count(a => a.Nivel == AlertaNivel.Grave);
        var avisos = alertas.Count - graves;
        Resumen = string.Join(" · ", new[]
        {
            graves == 0 ? null : graves == 1 ? "1 grave" : $"{graves} graves",
            avisos == 0 ? null : avisos == 1 ? "1 aviso" : $"{avisos} avisos",
        }.Where(p => p is not null));
        EmptyMessage = alertas.Count == 0 ? "Todo en orden: no hay nada que revisar." : null;
    }

    [RelayCommand]
    private void Go(AlertaViewModel? alerta)
    {
        var key = alerta?.Alerta.Destino switch
        {
            AlertaDestino.Entregas => ModuleViewModel.EntregasKey,
            AlertaDestino.Gastos => ModuleViewModel.DineroKey,
            _ => null,
        };
        if (key is not null)
        {
            _go?.Invoke(key);
        }
    }
}
