using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Panel principal; el menú depende del rol del usuario.</summary>
public partial class ShellViewModel : ViewModelBase
{
    private static readonly ModuleViewModel[] AllModules =
    [
        new("Inicio", "M12", "Resumen de ingresos, egresos y saldo del periodo.", ModuleIcons.Home, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.PadronKey, "M4", "Habitantes, familias y viviendas.", ModuleIcons.People, Panels.Admin),
        new(ModuleViewModel.CuotasKey, "M5", "Cuota de cada mes por familia y multas.", ModuleIcons.Calendar, Panels.Admin),
        new(ModuleViewModel.CobradoresKey, "M6", "Cobradores y asignación de viviendas.", ModuleIcons.Walk, Panels.Admin),
        new(ModuleViewModel.MisViviendasKey, "M6", "Viviendas que tiene asignadas para cobrar, con sus familias.", ModuleIcons.House, Panels.Cobrador),
        new(ModuleViewModel.CobranzaKey, "M7", "Busque el domicilio, marque los meses y multas que paga la familia y entregue el recibo.", ModuleIcons.Cash, Panels.Admin, Panels.Cobrador),
        new("Baños comunitarios", "M8", "Ingresos por turno o jornada.", ModuleIcons.Drop, Panels.Admin),
        new("Gastos", "M9", "Gastos por categoría con comprobante.", ModuleIcons.Receipt, Panels.Admin),
        new("Entregas y cortes", "M10", "Entregas al encargado y corte por cobrador.", ModuleIcons.Swap, Panels.Admin, Panels.Cobrador),
        new("Alertas", "M11", "Diferencias de conciliación y comprobantes faltantes.", ModuleIcons.Bell, Panels.Admin),
        new("Reportes", "M12", "Reportes por periodo, cobrador y rubro en PDF.", ModuleIcons.Chart, Panels.Admin),
        new(ModuleViewModel.AuditKey, "M3", "Quién hizo qué y cuándo; anulaciones con motivo.", ModuleIcons.History, Panels.Admin),
        new(ModuleViewModel.UsersKey, "M2", "Cuentas, roles y permisos.", ModuleIcons.Shield, Panels.Admin),
        new(ModuleViewModel.CommunitiesKey, "M1", "Alta de comunidades y de su primer administrador (requiere conexión).", ModuleIcons.Building, Panels.SuperAdmin),
    ];

    private readonly AuthService _auth;
    private readonly PreferencesStore _preferences;
    private bool? _sidebarChosen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SidebarWidth), nameof(SidebarToggleTip))]
    private bool _isSidebarCollapsed;
    private readonly Func<string, UserSession, ViewModelBase?>? _pages;
    private readonly Dictionary<string, ViewModelBase?> _pageCache = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentContent))]
    private ModuleViewModel _selectedModule;

    public ShellViewModel(UserSession session, ConnectionStatusViewModel connection, AuthService auth,
        ThemeViewModel theme, PreferencesStore preferences, Func<string, UserSession, ViewModelBase?>? pages = null)
    {
        _preferences = preferences;
        _sidebarChosen = preferences.Load().SidebarCollapsed;
        _isSidebarCollapsed = _sidebarChosen ?? false;
        Session = session;
        Theme = theme;
        Connection = connection;
        _auth = auth;
        _pages = pages;
        Modules = new ObservableCollection<ModuleViewModel>(ModulesFor(session.Panel));
        _selectedModule = Modules[0];
    }

    /// <summary>Pantalla del módulo elegido; los que aún no existen muestran su descripción.</summary>
    public ViewModelBase CurrentContent
    {
        get
        {
            var title = SelectedModule.Title;
            if (!_pageCache.TryGetValue(title, out var page))
            {
                page = _pages?.Invoke(title, Session);
                _pageCache[title] = page;
            }

            return page ?? SelectedModule;
        }
    }

    public UserSession Session { get; }

    public ThemeViewModel Theme { get; }

    public string Initials => Initial.Of(Session.Name);

    public string CommunityName => Session.CommunityName ?? "Todas las comunidades";

    public string UserName => Session.Name;

    public string Subtitle => Session.CommunityName is null ? RoleLabel : $"{RoleLabel} · {Session.CommunityName}";

    public string RoleLabel => Session.Panel switch
    {
        Panels.SuperAdmin => "Superadministrador",
        Panels.Admin => "Administrador",
        Panels.Cobrador => "Cobrador",
        _ => Session.Panel,
    };

    public ConnectionStatusViewModel Connection { get; }

    public ObservableCollection<ModuleViewModel> Modules { get; }

    public static IEnumerable<ModuleViewModel> ModulesFor(string panel) => AllModules.Where(m => m.Panels.Contains(panel));

    /// <summary>Ancho del menú lateral: completo o solo íconos.</summary>
    public double SidebarWidth => IsSidebarCollapsed ? 72 : 248;

    public string SidebarToggleTip => IsSidebarCollapsed ? "Mostrar menú" : "Ocultar menú";

    /// <summary>Ventanas menores a este ancho arrancan con el menú compacto si no se ha elegido.</summary>
    public const double NarrowWindowWidth = 1100;

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
        _sidebarChosen = IsSidebarCollapsed;
        var collapsed = IsSidebarCollapsed;
        _preferences.Update(p => p with { SidebarCollapsed = collapsed });
    }

    /// <summary>Si el usuario nunca eligió, en una ventana angosta el menú arranca compacto.</summary>
    public void ApplyDefaultForWidth(double windowWidth)
    {
        if (_sidebarChosen is null)
        {
            IsSidebarCollapsed = windowWidth < NarrowWindowWidth;
        }
    }

    [RelayCommand]
    private Task LogoutAsync() => _auth.LogoutAsync();
}
