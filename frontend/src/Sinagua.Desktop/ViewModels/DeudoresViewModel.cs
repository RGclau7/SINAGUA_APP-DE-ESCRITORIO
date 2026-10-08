using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public class DeudorRowViewModel(DeudorRow row)
{
    public DeudorRow Row { get; } = row;

    public string Titular => row.Titular;

    public string Initials => Initial.Of(row.Titular);

    public string Phone => CobranzaViewModel.Phone(row.Phone);

    public string Domicilio => row.Domicilio;

    public string Owed => PadronDirectory.Money(row.OwedCents);

    public string Detalle => (row.Periodos == 1 ? "1 periodo" : $"{row.Periodos} periodos")
        + (row.Multas == 0 ? "" : row.Multas == 1 ? " y 1 multa" : $" y {row.Multas} multas");

    public string Desde => $"Debe desde {row.Desde}";
}

/// <summary>Deudores: titulares con adeudo, del que más debe al que menos; "Cobrar" abre su cuadrícula.</summary>
public partial class DeudoresViewModel : ViewModelBase
{
    private readonly CobranzaDirectory _cobranza;
    private readonly UserSession _session;
    private readonly Action<Guid> _cobrar;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty]
    private string _pageLabel = "";

    [ObservableProperty]
    private string? _emptyMessage;

    [ObservableProperty]
    private string _resumen = "";

    public DeudoresViewModel(CobranzaDirectory cobranza, UserSession session, SyncService sync, Action<Guid> cobrar)
    {
        _cobranza = cobranza;
        _session = session;
        _cobrar = cobrar;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<DeudorRowViewModel> Rows { get; } = [];

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var page = await _cobranza.DeudoresAsync(_session, Search, Page);
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new DeudorRowViewModel(row));
        }
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} deudores";
        var r = await _cobranza.ResumenAsync(_session);
        Resumen = $"{r.ConAdeudo} de {r.Titulares} titulares deben · {PadronDirectory.Money(r.PorCobrarCents)} por cobrar";
        EmptyMessage = page.Total > 0 ? null : string.IsNullOrWhiteSpace(Search) ? "Nadie debe. Todos los titulares están al corriente." : "No hay deudores que coincidan con la búsqueda.";
    }

    [RelayCommand]
    private void Cobrar(DeudorRowViewModel? row)
    {
        if (row is not null)
        {
            _cobrar(row.Row.FamiliaId);
        }
    }

    private bool CanGoBack() => Page > 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private async Task PreviousPageAsync()
    {
        Page--;
        await RefreshAsync();
    }

    private bool CanGoForward() => Page < TotalPages;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private async Task NextPageAsync()
    {
        Page++;
        await RefreshAsync();
    }
}
