using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Un renglón: cuándo, quién, qué hizo y sobre qué comunidad.</summary>
public class SuperBitacoraRowViewModel(SuperBitacoraEntry e)
{
    public SuperBitacoraEntry Entry { get; } = e;

    public string When => e.CreatedAt?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "";

    public string Who => e.UserName ?? "El sistema";

    public string What => e.Label;

    public string Detail => string.Join(" · ", new[] { e.CommunityName is { } c ? "Comunidad: " + c : null, e.Detail }.Where(x => !string.IsNullOrWhiteSpace(x)));

    public bool HasDetail => Detail != "";

    public string Initials => SuperAdminsViewModel.InitialsOf(e.UserName ?? "Sistema");

    /// <summary>"accesos", "comunidades" o "cuentas".</summary>
    public string Category => e.Action switch
    {
        var a when a.StartsWith("auth.") || a.StartsWith("security_pin.") => "accesos",
        var a when a.StartsWith("community.") => "comunidades",
        _ => "cuentas",
    };

    public bool IsAcceso => Category == "accesos";

    public bool IsComunidad => Category == "comunidades";

    public bool IsCuenta => Category == "cuentas";

    public bool Matches(string search) => Sinagua.Core.Padron.PadronDirectory.SearchMatches(search, string.Join(" ", Who, What, Detail));
}

/// <summary>Una persona para filtrar la bitácora («Todos» es null).</summary>
public record SuperBitacoraFiltro(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Superadministrador: bitácora de lo que hicieron los superadministradores (solo lectura). No
/// muestra lo que pasa dentro de cada comunidad. Se filtra por persona y se cargan más con «Ver más».
/// Requiere conexión.
/// </summary>
public partial class SuperBitacoraViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private int _page = 1;

    [ObservableProperty] private string _listStatus = "Cargando…";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoreCommand))]
    private bool _hasMore;

    [ObservableProperty] private SuperBitacoraFiltro? _filtro;

    public SuperBitacoraViewModel(ISinaguaApi api)
    {
        _api = api;
        Filtros.Add(new SuperBitacoraFiltro(null, "Todos"));
        _filtro = Filtros[0];
        _ = LoadPeopleAsync();
        _ = RefreshAsync();
    }

    private readonly System.Collections.Generic.List<SuperBitacoraRowViewModel> _all = [];

    /// <summary>Renglones que se ven (con la búsqueda y la pestaña aplicadas).</summary>
    public ObservableCollection<SuperBitacoraRowViewModel> Rows { get; } = [];

    [ObservableProperty] private string _search = "";

    /// <summary>"todo", "accesos", "comunidades" o "cuentas".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTabTodo), nameof(IsTabAccesos), nameof(IsTabComunidades), nameof(IsTabCuentas))]
    private string _tab = "todo";

    public bool IsTabTodo { get => Tab == "todo"; set { if (value) Tab = "todo"; } }

    public bool IsTabAccesos { get => Tab == "accesos"; set { if (value) Tab = "accesos"; } }

    public bool IsTabComunidades { get => Tab == "comunidades"; set { if (value) Tab = "comunidades"; } }

    public bool IsTabCuentas { get => Tab == "cuentas"; set { if (value) Tab = "cuentas"; } }

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnTabChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var r in _all.Where(r => (Tab == "todo" || r.Category == Tab) && r.Matches(Search)))
        {
            Rows.Add(r);
        }
        ListStatus = _all.Count == 0 ? "Todavía no hay registros."
            : Rows.Count == 0 ? "Nada coincide con la búsqueda."
            : $"{Rows.Count} registros" + (HasMore ? " (hay más)" : "");
    }

    public ObservableCollection<SuperBitacoraFiltro> Filtros { get; } = [];

    partial void OnFiltroChanged(SuperBitacoraFiltro? value) => _ = RefreshAsync();

    private async Task LoadPeopleAsync()
    {
        try
        {
            foreach (var s in await _api.GetSuperAdminsAsync())
            {
                Filtros.Add(new SuperBitacoraFiltro(s.Id, s.Name));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            // Sin la lista de personas se puede ver la bitácora completa.
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        _page = 1;
        _all.Clear();
        await LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(HasMore))]
    private async Task MoreAsync()
    {
        _page++;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var items = await _api.GetSuperBitacoraAsync(_page, Filtro?.Id);
            foreach (var e in items)
            {
                _all.Add(new SuperBitacoraRowViewModel(e));
            }
            HasMore = items.Count == 30;
            ApplyFilter();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: la bitácora necesita internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }
}
