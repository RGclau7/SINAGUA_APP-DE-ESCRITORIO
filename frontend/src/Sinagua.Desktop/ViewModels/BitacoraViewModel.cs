using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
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

public record ChangeRow(string Field, string Before, string After);

/// <summary>Un registro de la bitácora contado en palabras sencillas (ver AuditDescriber).</summary>
public class AuditRowViewModel
{
    public AuditRowViewModel(AuditEntry entry, Func<string?, string?> nameOf, DateTimeOffset now)
    {
        Entry = entry;
        var description = AuditDescriber.Describe(entry, nameOf);
        Sentence = description.Sentence;
        Kind = description.Kind;
        Changes = description.Changes.Select(c => new ChangeRow(c.Field, c.Before, c.After)).ToList();
        Notes = description.Notes;
        When = FriendlyDate.Short(entry.CreatedAtValue, now);
        WhenLong = FriendlyDate.Long(entry.CreatedAtValue, now);
    }

    public AuditEntry Entry { get; }

    public string Sentence { get; }

    public AuditKind Kind { get; }

    public IReadOnlyList<ChangeRow> Changes { get; }

    public IReadOnlyList<string> Notes { get; }

    public bool HasChanges => Changes.Count > 0;

    public bool HasNotes => Notes.Count > 0;

    public string When { get; }

    public string WhenLong { get; }

    public string Who => Entry.UserName ?? "El sistema";

    public string Initials => Entry.UserName is null ? "S" : Initial.Of(Entry.UserName);

    public string CategoryLabel => AuditQuery.Categories.TryGetValue(Entry.Category, out var label) ? label : "Otros";

    public bool IsVoid => Kind == AuditKind.Voided;

    public bool IsWarning => Kind == AuditKind.Warning;

    public bool IsCreated => Kind == AuditKind.Created;

    public bool IsChanged => Kind == AuditKind.Changed;

    public bool IsDisabled => Kind == AuditKind.Disabled;

    public bool IsAccess => Kind == AuditKind.Access;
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
    [ObservableProperty] private DateOnly? _fromDate;
    [ObservableProperty] private DateOnly? _toDate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty] private string _pageLabel = "";
    [ObservableProperty] private string? _emptyMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailJson), nameof(DetailHashShort), nameof(DetailEntity))]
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

    /// <summary>Para "Detalles técnicos": qué registro es, con su identificador.</summary>
    public string DetailEntity => Selected?.Entry is { } e ? $"Registro n.º {e.Id} · {e.Action}" + (e.Entity is null ? "" : $" · {e.Entity} {e.EntityId}") : "";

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

    partial void OnFromDateChanged(DateOnly? value) => Reload();

    partial void OnToDateChanged(DateOnly? value) => Reload();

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
            FromDate,
            ToDate);
        var result = await _query.SearchAsync(_session, filter, Page);
        var names = await _query.KnownNamesAsync();
        var now = DateTimeOffset.Now;

        _refreshing = true;
        Rows.Clear();
        foreach (var entry in result.Entries)
        {
            Rows.Add(new AuditRowViewModel(entry, id => id is not null && names.TryGetValue(id, out var n) ? n : null, now));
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
