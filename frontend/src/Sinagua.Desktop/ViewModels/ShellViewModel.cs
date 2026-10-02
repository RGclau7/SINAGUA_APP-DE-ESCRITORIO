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
        new("Padrón", "M4", "Habitantes, familias y viviendas.", ModuleIcons.People, Panels.Admin),
        new("Cuotas y cargos", "M5", "Periodos, cuotas vigentes y generación de cargos por familia.", ModuleIcons.Calendar, Panels.Admin),
        new("Cobradores", "M6", "Cobradores y asignación de viviendas.", ModuleIcons.Walk, Panels.Admin),
        new("Cobranza", "M7", "Pagos, recibos con folio, adeudos y multas.", ModuleIcons.Cash, Panels.Admin, Panels.Cobrador),
        new("Baños comunitarios", "M8", "Ingresos por turno o jornada.", ModuleIcons.Drop, Panels.Admin),
        new("Gastos", "M9", "Gastos por categoría con comprobante.", ModuleIcons.Receipt, Panels.Admin),
        new("Entregas y cortes", "M10", "Entregas al encargado y corte por cobrador.", ModuleIcons.Swap, Panels.Admin, Panels.Cobrador),
        new("Alertas", "M11", "Diferencias de conciliación y comprobantes faltantes.", ModuleIcons.Bell, Panels.Admin),
        new("Reportes", "M12", "Reportes por periodo, cobrador y rubro en PDF.", ModuleIcons.Chart, Panels.Admin),
        new("Bitácora", "M3", "Quién hizo qué y cuándo; anulaciones con motivo.", ModuleIcons.History, Panels.Admin),
        new(ModuleViewModel.UsersKey, "M2", "Cuentas, roles y permisos.", ModuleIcons.Shield, Panels.Admin),
        new("Comunidades", "M1", "Alta de comunidades y de su primer administrador (requiere conexión).", ModuleIcons.Building, Panels.SuperAdmin),
    ];

    private readonly AuthService _auth;
    private readonly Func<UserSession, UsersViewModel>? _usersFactory;
    private UsersViewModel? _users;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentContent))]
    private ModuleViewModel _selectedModule;

    public ShellViewModel(UserSession session, ConnectionStatusViewModel connection, AuthService auth,
        ThemeViewModel theme, Func<UserSession, UsersViewModel>? usersFactory = null)
    {
        Session = session;
        Theme = theme;
        Connection = connection;
        _auth = auth;
        _usersFactory = usersFactory;
        Modules = new ObservableCollection<ModuleViewModel>(ModulesFor(session.Panel));
        _selectedModule = Modules[0];
    }

    /// <summary>Pantalla del módulo elegido; los que aún no existen muestran su descripción.</summary>
    public ViewModelBase CurrentContent => SelectedModule.Title == ModuleViewModel.UsersKey && _usersFactory is not null
        ? _users ??= _usersFactory(Session)
        : SelectedModule;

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

    [RelayCommand]
    private Task LogoutAsync() => _auth.LogoutAsync();
}
