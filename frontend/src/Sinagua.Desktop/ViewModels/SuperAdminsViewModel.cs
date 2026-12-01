using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Una fila: nombre, correo y si ya activó su cuenta.</summary>
public class SuperAdminRowViewModel(SuperAdminInfo s)
{
    public SuperAdminInfo Info { get; } = s;

    public string Name => s.Name;

    public string Initials => SuperAdminsViewModel.InitialsOf(s.Name);

    /// <summary>Es la cuenta con la que se entró: se marca con la etiqueta «Tú».</summary>
    public bool IsMe => s.IsMe;

    public string Email => s.Email;

    public string Phone => s.Phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "";

    public bool HasPhone => Phone != "";

    public string EstadoLabel => s.Status switch
    {
        "active" => "Activo",
        "pending" => "Falta activar",
        _ => "Desactivado",
    };

    public bool IsActive => s.Status == "active";

    /// <summary>Permisos que tiene (sin lista = todos).</summary>
    public IReadOnlyList<string> Permisos => s.Permisos ?? SuperPermisos.Todos.Select(p => p.Key).ToList();

    public string PermisosLabel => Permisos.Count switch
    {
        0 => "Sin permisos: solo ve las comunidades",
        var n when n == SuperPermisos.Todos.Count => "Todos los permisos",
        1 => "1 permiso de " + SuperPermisos.Todos.Count,
        var n => $"{n} permisos de {SuperPermisos.Todos.Count}",
    };

    public bool IsPending => s.Status == "pending";
}

/// <summary>Un permiso en el formulario: se marca para darlo; solo se puede dar lo que uno tiene.</summary>
public partial class PermisoOptionViewModel(string key, string label, Action? changed = null) : ObservableObject
{
    partial void OnIsCheckedChanged(bool value) => changed?.Invoke();

    public string Key { get; } = key;

    public string Label { get; } = label;

    [ObservableProperty] private bool _isChecked;

    [ObservableProperty] private bool _isEnabled = true;
}

/// <summary>Un permiso en la ficha de solo lectura: lo tiene o no.</summary>
public record PermisoVistaViewModel(string Label, bool Tiene)
{
    public bool NoTiene => !Tiene;
}

/// <summary>
/// Superadministrador: quiénes más administran SINAGUA, alta de otro superadministrador y
/// corrección de datos. Al darle clic a una fila se ve su ficha (solo para leer); «Editar» la abre para cambiarla.
/// El alta pide el PIN de seguridad de quien la hace, porque da acceso a todas las comunidades;
/// a la persona nueva le llega un PIN por correo para activar su cuenta (igual que a un administrador).
/// Requiere conexión.
/// </summary>
public partial class SuperAdminsViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;

    [ObservableProperty] private bool _isFormOpen;
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _listStatus = "Cargando…";

    [ObservableProperty] private string _formName = "";
    [ObservableProperty] private string _formEmail = "";
    [ObservableProperty] private string _formPin = "";
    [ObservableProperty] private string _formPhone = "";

    /// <summary>A quién se le están corrigiendo los datos; null si se da de alta a alguien nuevo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsAdding), nameof(FormTitle), nameof(SendLabel), nameof(FormIntro), nameof(PermisosHelp), nameof(PhoneLabel), nameof(ShowPermisosHelp))]
    private SuperAdminInfo? _editing;

    /// <summary>A quién se está viendo (ficha solo para leer); null si se edita o se da de alta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewing), nameof(IsFormMode), nameof(FormTitle), nameof(ViewInitials), nameof(CanEditViewing), nameof(ViewName), nameof(ViewEmail),
        nameof(ViewPhone), nameof(ViewEstado), nameof(ViewPermisos), nameof(ViewPermisosResumen), nameof(ViewPermisosDados), nameof(ViewSinPermisos), nameof(ViewIsActive), nameof(ViewIsPending))]
    private SuperAdminInfo? _viewing;

    public bool IsViewing => Viewing is not null;

    public string ViewInitials => InitialsOf(Viewing?.Name);

    public static string InitialsOf(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[1][..1]).ToUpperInvariant(),
        };
    }

    /// <summary>Solo los permisos que tiene, como etiquetas.</summary>
    public IReadOnlyList<string> ViewPermisosDados => ViewPermisos.Where(p => p.Tiene).Select(p => p.Label).ToList();

    public bool ViewSinPermisos => IsViewing && ViewPermisosDados.Count == 0;

    public bool ViewIsActive => Viewing?.Status == "active";

    public bool ViewIsPending => Viewing?.Status == "pending";

    /// <summary>Al editarse a sí mismo se avisa que sus permisos los cambia otro.</summary>
    public bool ShowPermisosHelp => Editing?.IsMe == true;

    /// <summary>Formulario con campos (alta o edición).</summary>
    public bool IsFormMode => Viewing is null;

    /// <summary>«Editar» aparece en su propia ficha, o en la de otro si uno tiene el permiso.</summary>
    public bool CanEditViewing => Viewing is { } v && (v.IsMe || CanManage);

    public string ViewName => Viewing?.Name ?? "";

    public string ViewEmail => Viewing?.Email ?? "";

    public string ViewPhone => Viewing?.Phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "Sin teléfono";

    public string ViewEstado => Viewing is { } v ? new SuperAdminRowViewModel(v).EstadoLabel : "";

    public string ViewPermisosResumen => Viewing is { } v ? new SuperAdminRowViewModel(v).PermisosLabel : "";

    /// <summary>Todos los permisos, con si los tiene o no.</summary>
    public IReadOnlyList<PermisoVistaViewModel> ViewPermisos => Viewing is { } v
        ? SuperPermisos.Todos.Select(p => new PermisoVistaViewModel(p.Label, new SuperAdminRowViewModel(v).Permisos.Contains(p.Key))).ToList()
        : [];

    /// <summary>Abre la ficha de un superadministrador, solo para leer.</summary>
    public void View(SuperAdminInfo who)
    {
        Error = null;
        Editing = null;
        Viewing = who;
        IsFormOpen = true;
    }

    [RelayCommand]
    private void EditViewing()
    {
        if (Viewing is { } who) Edit(who);
    }

    /// <summary>Fila elegida en la lista: abre su ficha (solo para leer) y se vuelve a limpiar.</summary>
    [ObservableProperty] private SuperAdminRowViewModel? _selectedRow;

    public bool IsEditing => Editing is not null;

    public bool IsAdding => Editing is null;

    public string FormTitle => Viewing is not null ? "Superadministrador"
        : Editing is null ? "Nuevo superadministrador" : "Editar superadministrador";

    public string SendLabel => Editing is null ? "Crear" : "Guardar";

    public string FormIntro => Editing is null
        ? "Tendrá solo los permisos que usted le dé. Le llega un PIN por correo para activar su cuenta con su contraseña y su foto."
        : "Corrija lo que haga falta. El cambio queda en la bitácora con su nombre.";

    partial void OnSelectedRowChanged(SuperAdminRowViewModel? value)
    {
        if (value is null) return;
        View(value.Info);
        SelectedRow = null;
    }

    /// <summary>Abre la corrección de datos de un superadministrador (el propio o el de otro).</summary>
    public void Edit(SuperAdminInfo who)
    {
        if (!who.IsMe && !CanManage)
        {
            Notice = "Su cuenta no tiene permiso para editar a otros superadministradores. Puede corregir sus propios datos.";
            return;
        }
        Error = null;
        LoadPermisos(who.Permisos ?? SuperPermisos.Todos.Select(p => p.Key).ToList(), editable: !who.IsMe);
        Viewing = null;
        Editing = who;
        FormName = who.Name;
        FormEmail = who.Email;
        FormPhone = who.Phone ?? "";
        FormPin = "";
        IsFormOpen = true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isBusy;

    public SuperAdminsViewModel(ISinaguaApi api)
    {
        _api = api;
        PermisoOptions = new(SuperPermisos.Todos.Select(p => new PermisoOptionViewModel(p.Key, p.Label, PermisoChanged)));
        _ = RefreshAsync();
    }

    private readonly System.Collections.Generic.List<SuperAdminRowViewModel> _all = [];

    /// <summary>Filas que se ven (con búsqueda y filtro aplicados).</summary>
    public ObservableCollection<SuperAdminRowViewModel> Rows { get; } = [];

    [ObservableProperty] private string _search = "";

    /// <summary>"todos", "activos" o "pendientes".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterActive), nameof(IsFilterPending))]
    private string _filter = "todos";

    public bool IsFilterAll { get => Filter == "todos"; set { if (value) Filter = "todos"; } }

    public bool IsFilterActive { get => Filter == "activos"; set { if (value) Filter = "activos"; } }

    public bool IsFilterPending { get => Filter == "pendientes"; set { if (value) Filter = "pendientes"; } }

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var r in _all.Where(r => (Filter == "todos" || (Filter == "activos" ? r.IsActive : r.IsPending))
                     && Sinagua.Core.Padron.PadronDirectory.SearchMatches(Search, r.Name + " " + r.Email)))
        {
            Rows.Add(r);
        }
        ListStatus = Rows.Count == 1 ? "1 superadministrador" : $"{Rows.Count} superadministradores";
    }

    /// <summary>Casillas de permisos del formulario.</summary>
    public ObservableCollection<PermisoOptionViewModel> PermisoOptions { get; }

    private bool _syncingTodos;

    /// <summary>«Todos los permisos»: marca o desmarca todas las casillas que uno puede dar.</summary>
    public bool? TodosLosPermisos
    {
        get
        {
            var marcados = PermisoOptions.Count(o => o.IsChecked);
            return marcados == PermisoOptions.Count ? true : marcados == 0 ? false : null;
        }
        set
        {
            _syncingTodos = true;
            foreach (var o in PermisoOptions.Where(o => o.IsEnabled))
            {
                o.IsChecked = value == true;
            }
            _syncingTodos = false;
            OnPropertyChanged(nameof(TodosLosPermisos));
            OnPropertyChanged(nameof(TodosChip));
        }
    }

    /// <summary>Botón «Todos»: encendido solo si están todos.</summary>
    public bool TodosChip
    {
        get => TodosLosPermisos == true;
        set => TodosLosPermisos = value;
    }

    /// <summary>La casilla «Todos» se puede tocar si hay algo que dar o quitar.</summary>
    public bool CanToggleTodos => PermisoOptions.Any(o => o.IsEnabled);

    private void PermisoChanged()
    {
        if (!_syncingTodos)
        {
            OnPropertyChanged(nameof(TodosLosPermisos));
            OnPropertyChanged(nameof(TodosChip));
        }
    }

    /// <summary>Mis permisos (de mi fila en la lista).</summary>
    public IReadOnlyList<string> MisPermisos => _all.FirstOrDefault(r => r.Info.IsMe)?.Permisos ?? [];

    /// <summary>¿Puedo agregar y editar a otros superadministradores?</summary>
    public bool CanManage => MisPermisos.Contains(SuperPermisos.SuperAdmins);

    /// <summary>Al editarme a mí mismo, los permisos solo se ven (los cambia otro superadministrador).</summary>
    public string PhoneLabel => "Teléfono";

    public string PermisosHelp => Editing?.IsMe == true
        ? "Solo otro superadministrador puede cambiar sus permisos."
        : "Elija si le da todos los permisos o solo algunos. Solo puede dar los que usted tiene. Ver la lista de comunidades siempre se puede.";

    public bool HasError => Error is not null;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await _api.GetSuperAdminsAsync();
            _all.Clear();
            foreach (var s in list)
            {
                _all.Add(new SuperAdminRowViewModel(s));
            }
            ApplyFilter();
            OnPropertyChanged(nameof(MisPermisos));
            OnPropertyChanged(nameof(CanManage));
            NewCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: esta lista necesita internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }

    private void LoadPermisos(IReadOnlyList<string> marcados, bool editable)
    {
        var mios = MisPermisos;
        foreach (var o in PermisoOptions)
        {
            o.IsChecked = marcados.Contains(o.Key);
            // Solo se puede dar o quitar lo que uno tiene.
            o.IsEnabled = editable && mios.Contains(o.Key);
        }
        OnPropertyChanged(nameof(TodosLosPermisos));
        OnPropertyChanged(nameof(TodosChip));
        OnPropertyChanged(nameof(CanToggleTodos));
    }

    [RelayCommand(CanExecute = nameof(CanManage))]
    private void New()
    {
        Error = null;
        Editing = null;
        Viewing = null;
        LoadPermisos([], editable: true);
        FormName = FormEmail = FormPin = FormPhone = "";
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Editing = null;
        Viewing = null;
        FormPin = "";
    }

    private bool CanSend() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var phone = new string(FormPhone.Where(char.IsDigit).ToArray());
        var check = FormCheck.New()
            .When(FormName.Trim().Length < 3, "FormName", "Escriba el nombre completo")
            .When(!Registration.IsEmail(FormEmail.Trim()), "FormEmail", "Escriba un correo válido")
            .When(IsAdding && phone.Length != 10, "FormPhone", "Escriba un teléfono de 10 dígitos")
            .When(IsEditing && phone.Length is not (0 or 10), "FormPhone", "El teléfono debe tener 10 dígitos")
            .When(IsAdding && !PermisoOptions.Any(o => o.IsChecked), "Permisos", "Elija al menos un permiso")
            .Text(FormPin, "FormPin", "Escriba su PIN de seguridad (6 números)");
        if (check.Warn())
        {
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var email = FormEmail.Trim().ToLowerInvariant();
            var permisos = PermisoOptions.Where(o => o.IsChecked).Select(o => o.Key).ToList();
            if (Editing is { } who)
            {
                var saved = await _api.UpdateSuperAdminAsync(who.Id, new UpdateSuperAdminRequest(FormName.Trim(), email, phone == "" ? null : phone, FormPin.Trim(), permisos));
                Notice = saved.IsMe ? "Sus datos quedaron guardados." : $"Los datos de {saved.Name} quedaron guardados.";
                if (saved.Status == "pending" && !string.Equals(who.Email, saved.Email, StringComparison.OrdinalIgnoreCase))
                {
                    Notice += $" Le llegó un PIN nuevo a {saved.Email} para activar su cuenta.";
                }
            }
            else
            {
                var nuevo = await _api.InviteSuperAdminAsync(new InviteSuperAdminRequest(FormName.Trim(), email, FormPin.Trim(), permisos, phone));
                Notice = $"Listo. A {nuevo.Email} le llegó un PIN para activar su cuenta de superadministrador. Queda en la bitácora que usted lo dio de alta.";
            }
            IsFormOpen = false;
            FormPin = "";
            Editing = null;
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Sin conexión: para dar de alta a un superadministrador se necesita internet.";
        }
        catch (ApiException ex)
        {
            Error = ex.Code == "pin_not_set"
                ? "Primero cree su PIN de seguridad: en Comunidades, botón «Mi PIN»."
                : ex.Describe();
            if (ex.Code is "pin_invalid" or "pin_locked")
            {
                FormPin = "";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
