using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public record UserOption(Guid? Value, string Label);

public record CategoryOption(string? Value, string Label);

public class AuditRowViewModel(AuditEntry entry)
{
    public AuditEntry Entry { get; } = entry;

    public string When => Entry.CreatedAtValue.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public string Label => Entry.Label;

    public string Who => Entry.UserName ?? "Sistema";

    public string Initials => Entry.UserName is null ? "—" : Initial.Of(Entry.UserName);

    public string CategoryLabel => AuditQuery.Categories.TryGetValue(Entry.Category, out var label) ? label : Entry.Category;

    public bool IsVoid => Entry.Action == "movement.voided";

    public bool IsWarning => Entry.Action is "auth.failed" or "auth.locked" or "sync.rejected" or "auth.rejected_inactive";

    public string? What => Entry.Entity is null ? null : $"{Entry.Entity} · {Entry.EntityId?[..Math.Min(8, Entry.EntityId.Length)]}";
}

/// <summary>
/// CDU24: bitácora de la comunidad, de solo lectura. Se consulta en el equipo (también sin
/// conexión); lo más reciente llega al sincronizar.
/// </summary>
public partial class BitacoraViewModel : ViewModelBase
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly AuditQuery _query;
    private readonly UserSession _session;

    [ObservableProperty] private UserOption _userFilter;
    [ObservableProperty] private CategoryOption _categoryFilter;
    [ObservableProperty] private DateTimeOffset? _fromDate;
    [ObservableProperty] private DateTimeOffset? _toDate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty] private string _pageLabel = "";
    [ObservableProperty] private string? _emptyMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailJson), nameof(DetailWhen), nameof(DetailWho), nameof(DetailHashShort))]
    private AuditRowViewModel? _selected;

    [ObservableProperty] private bool _isDetailOpen;

    private bool _refreshing;

    public BitacoraViewModel(AuditQuery query, UserSession session, SyncService sync)
    {
        _query = query;
        _session = session;
        _userFilter = AllUsers;
        _categoryFilter = AllCategories;
        Categories = [AllCategories, .. AuditQuery.Categories.Select(c => new CategoryOption(c.Key, c.Value))];
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public static UserOption AllUsers { get; } = new(null, "Todos los usuarios");

    public static CategoryOption AllCategories { get; } = new(null, "Todos los tipos");

    public ObservableCollection<UserOption> Users { get; } = [AllUsers];

    public CategoryOption[] Categories { get; }

    public ObservableCollection<AuditRowViewModel> Rows { get; } = [];

    public string DetailWhen => Selected?.Entry.CreatedAtValue.ToLocalTime().ToString("dddd d 'de' MMMM 'de' yyyy, HH:mm:ss") ?? "";

    public string DetailWho => Selected?.Who ?? "";

    /// <summary>Huella abreviada para mostrar; la completa se puede copiar.</summary>
    public string DetailHashShort => Selected?.Entry.Hash is { Length: > 24 } h ? $"{h[..12]}…{h[^12..]}" : Selected?.Entry.Hash ?? "";

    public string DetailJson
    {
        get
        {
            if (Selected?.Entry.DataJson is not { } json)
            {
                return "Sin datos adicionales.";
            }

            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc.RootElement, Pretty);
        }
    }

    partial void OnUserFilterChanged(UserOption value) => Reload();

    partial void OnCategoryFilterChanged(CategoryOption value) => Reload();

    partial void OnFromDateChanged(DateTimeOffset? value) => Reload();

    partial void OnToDateChanged(DateTimeOffset? value) => Reload();

    partial void OnSelectedChanged(AuditRowViewModel? value)
    {
        if (value is not null && !_refreshing)
        {
            IsDetailOpen = true;
        }
    }

    private void Reload()
    {
        Page = 1;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var filter = new AuditFilter(
            UserFilter?.Value,
            CategoryFilter?.Value,
            FromDate is { } f ? DateOnly.FromDateTime(f.Date) : null,
            ToDate is { } t ? DateOnly.FromDateTime(t.Date) : null);
        var result = await _query.SearchAsync(_session, filter, Page);

        _refreshing = true;
        Rows.Clear();
        foreach (var entry in result.Entries)
        {
            Rows.Add(new AuditRowViewModel(entry));
        }
        _refreshing = false;

        Page = result.Page;
        TotalPages = result.TotalPages;
        PageLabel = $"Página {result.Page} de {result.TotalPages} · {result.Total} registros";
        EmptyMessage = result.Total == 0 ? "No hay registros para los filtros elegidos." : null;

        var users = await _query.UsersAsync(_session);
        foreach (var user in users.Where(u => Users.All(o => o.Value != u.Id)))
        {
            Users.Add(new UserOption(user.Id, user.Name));
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        UserFilter = AllUsers;
        CategoryFilter = AllCategories;
        FromDate = null;
        ToDate = null;
    }

    [RelayCommand]
    private void CloseDetail()
    {
        IsDetailOpen = false;
        Selected = null;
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
