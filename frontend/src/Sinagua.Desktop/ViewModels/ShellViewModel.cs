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
        new(ModuleViewModel.HomeKey, "M7", "El mes en curso, los días de cobro y el dinero de la comunidad.", ModuleIcons.Home, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.PadronKey, "M4", "Titulares (quienes pagan el agua), sus casas e integrantes.", ModuleIcons.People, Panels.Admin),
        new(ModuleViewModel.CuotasKey, "M5", "Cómo se cobra: días de pago, multa y paquetes de casa con su cuota.", ModuleIcons.Calendar, Panels.Admin),
        new(ModuleViewModel.CobranzaKey, "M7", "Busque al titular, vea quién debe, marque lo que paga y entregue el recibo.", ModuleIcons.Cash, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.IngresosKey, "M8", "Dinero que entra además de las cuotas (baños, salón…), cada categoría con su saldo.", ModuleIcons.Drop, Panels.Admin),
        new(ModuleViewModel.GastosKey, "M9", "Lo que se gasta, de qué fondo sale y su comprobante.", ModuleIcons.Receipt, Panels.Admin),
        new(ModuleViewModel.EntregasKey, "M10", "Lo que cada quien cobró y entrega al encargado; el corte se imprime.", ModuleIcons.Swap, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.AlertasKey, "M11", "Lo que hay que revisar: diferencias en entregas, comprobantes faltantes…", ModuleIcons.Bell, Panels.Admin),
        new(ModuleViewModel.ReportesKey, "M12", "Resumen del periodo, cobranza por cobrador, adeudos, gastos e ingresos en PDF.", ModuleIcons.Chart, Panels.Admin),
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

    /// <summary>Lleva a otro módulo (desde los botones de Inicio) y, si se pide, hace algo ahí.</summary>
    public async Task NavigateAsync(string key, Func<ViewModelBase, Task>? then = null)
    {
        if (Modules.FirstOrDefault(m => m.Title == key) is not { } module)
        {
            return;
        }

        SelectedModule = module;
        if (then is not null)
        {
            await then(CurrentContent);
        }
    }
}
