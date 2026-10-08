using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Inicio: lo más usado en botones grandes (Cobrar, Deudores —Cobranza filtrada—, Registrar titular, Cómo se cobra),
/// si hoy es día de cobro y unos números del día.
/// </summary>
public partial class HomeViewModel : ViewModelBase
{
    private readonly CobranzaDirectory _cobranza;
    private readonly AjustesDirectory? _ajustes;
    private readonly UserSession _session;
    private readonly Action<string, string?> _navigate;

    [ObservableProperty]
    private string _payDayText = "";

    [ObservableProperty]
    private bool _isPayDay = true;

    [ObservableProperty]
    private string _comoSeCobra = "";

    [ObservableProperty]
    private string _titulares = "—";

    [ObservableProperty]
    private string _deudores = "—";

    [ObservableProperty]
    private string _porCobrar = "—";

    [ObservableProperty]
    private string _cobradoHoy = "—";

    public HomeViewModel(CobranzaDirectory cobranza, AjustesDirectory? ajustes, UserSession session, SyncService sync, Action<string, string?> navigate)
    {
        _cobranza = cobranza;
        _ajustes = ajustes;
        _session = session;
        _navigate = navigate;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public string Greeting => $"Hola, {_session.Name.Split(' ')[0]}";

    public bool IsAdmin => _session.Panel == Panels.Admin;

    public async Task RefreshAsync()
    {
        if (_ajustes is not null)
        {
            var a = await _ajustes.GetAsync();
            (IsPayDay, PayDayText) = AjustesDirectory.Today(a, DateTime.Today);
            ComoSeCobra = AjustesDirectory.Describe(a);
        }

        var r = await _cobranza.ResumenAsync(_session);
        Titulares = r.Titulares.ToString();
        Deudores = r.ConAdeudo.ToString();
        PorCobrar = PadronDirectory.Money(r.PorCobrarCents);
        CobradoHoy = r.RecibosHoy == 0 ? "$0.00" : $"{PadronDirectory.Money(r.CobradoHoyCents)} · {r.RecibosHoy} recibo(s)";
    }

    [RelayCommand]
    private void Cobrar() => _navigate(ModuleViewModel.CobranzaKey, "todos");

    [RelayCommand]
    private void VerDeudores() => _navigate(ModuleViewModel.CobranzaKey, "deben");

    [RelayCommand]
    private void RegistrarTitular() => _navigate(ModuleViewModel.PadronKey, "nuevo");

    [RelayCommand]
    private void ComoSeCobraPantalla() => _navigate(ModuleViewModel.CuotasKey, null);
}
