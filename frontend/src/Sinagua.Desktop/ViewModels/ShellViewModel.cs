using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Panel principal; el menú depende del rol del usuario.</summary>
public partial class ShellViewModel : ViewModelBase
{
    private static readonly ModuleViewModel[] AllModules =
    [
        new(ModuleViewModel.HomeKey, "M7", "El mes en curso, los días de cobro y el dinero de la comunidad.", ModuleIcons.Home, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.PadronKey, "M4", "Titulares (quienes pagan el agua) y sus casas.", ModuleIcons.People, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.CuotasKey, "M5", "Cómo se cobra: días de pago, multa y paquetes de casa con su cuota.", ModuleIcons.Calendar, Panels.Admin),
        new(ModuleViewModel.CobranzaKey, "M7", "Busque al titular, vea quién debe, marque lo que paga y entregue el recibo.", ModuleIcons.Cash, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.DineroKey, "M8", "Entradas además de las cuotas (baños, salón…) y salidas (gastos con su comprobante), cada fondo con su saldo.", ModuleIcons.Receipt, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.AutorizacionesKey, "M8", "Códigos para que un cobrador registre una salida que pasa el tope.", ModuleIcons.Key, Panels.Admin),
        new(ModuleViewModel.EntregasKey, "M10", "Lo que cada quien cobró y entrega al encargado; el corte se imprime.", ModuleIcons.Swap, Panels.Admin, Panels.Cobrador),
        new(ModuleViewModel.AlertasKey, "M11", "Lo que hay que revisar: diferencias en entregas, comprobantes faltantes…", ModuleIcons.Bell, Panels.Admin) { InMenu = false },
        new(ModuleViewModel.ReportesKey, "M12", "Resumen del periodo, cobranza por cobrador, adeudos, gastos e ingresos en PDF.", ModuleIcons.Chart, Panels.Admin),
        new(ModuleViewModel.AuditKey, "M3", "Quién hizo qué y cuándo; anulaciones con motivo.", ModuleIcons.History, Panels.Admin),
        new(ModuleViewModel.PaginaWebKey, "M15", "Publicar los totales de la comunidad en la página web, su foto y su ubicación.", ModuleIcons.Globe, Panels.Admin),
        new(ModuleViewModel.UsersKey, "M2", "Cuentas, roles y permisos.", ModuleIcons.Shield, Panels.Admin),
        new(ModuleViewModel.CommunitiesKey, "M1", "Alta de comunidades y de su primer administrador (requiere conexión).", ModuleIcons.Building, Panels.SuperAdmin),
        new(ModuleViewModel.SuperAdminsKey, "M1", "Quiénes más administran SINAGUA y alta de otro superadministrador (requiere conexión).", ModuleIcons.Key, Panels.SuperAdmin),
        new(ModuleViewModel.SuperBitacoraKey, "M3", "Altas, cambios y entradas de los superadministradores.", ModuleIcons.History, Panels.SuperAdmin) { Label = "Bitácora" },
        new(ModuleViewModel.PerfilKey, "M2", "Sus datos y su foto.", ModuleIcons.Shield, Panels.Admin, Panels.Cobrador, Panels.SuperAdmin) { InMenu = false },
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
    [NotifyPropertyChangedFor(nameof(CurrentContent), nameof(MenuSelection))]
    private ModuleViewModel _selectedModule;

    public ShellViewModel(UserSession session, ConnectionStatusViewModel connection, AuthService auth,
        ThemeViewModel theme, PreferencesStore preferences, Func<string, UserSession, ViewModelBase?>? pages = null,
        AjustesDirectory? ajustes = null, SyncService? sync = null)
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
        MenuModules = new ObservableCollection<ModuleViewModel>(Modules.Where(m => m.InMenu));
        _selectedModule = Modules[0];
        AlertasModule = Modules.FirstOrDefault(m => m.Title == ModuleViewModel.AlertasKey);

        // Guía de primera vez: primero cómo se cobra; luego, globos por cada herramienta.
        Guide = new GuideViewModel(Modules, ajustes, session, preferences, sync);
        Guide.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GuideViewModel.Phase))
            {
                ApplyLocks();
            }
        };
        Guide.NavigationRequested += (_, key) => _ = NavigateAsync(key, page =>
        {
            if (page is CuotasViewModel cuotas)
            {
                cuotas.IsAjustes = true;
            }

            return Task.CompletedTask;
        });

        // La campanita muestra cuántas alertas hay sin tener que abrir la pantalla.
        if (AlertasModule is not null && Page(AlertasModule.Title) is AlertasViewModel alertas)
        {
            Alertas = alertas;
            alertas.Rows.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(AlertCount));
                OnPropertyChanged(nameof(HasAlerts));
                OnPropertyChanged(nameof(AlertTip));
            };
        }
    }

    public GuideViewModel Guide { get; }

    /// <summary>Mientras falta decir cómo se cobra, la campanita también espera.</summary>
    public bool IsBellEnabled => !Guide.IsSetup;

    private void ApplyLocks()
    {
        foreach (var m in Modules)
        {
            m.IsLocked = Guide.IsSetup && m.Title != ModuleViewModel.CuotasKey && m.Title != ModuleViewModel.PerfilKey;
        }

        OnPropertyChanged(nameof(IsBellEnabled));
    }

    partial void OnSelectedModuleChanged(ModuleViewModel value) => Guide.OnModuleSelected(value.Title);

    /// <summary>Arranca la guía (al entrar).</summary>
    public Task StartGuideAsync() => Guide.StartAsync();

    /// <summary>Lo que se ve en el menú lateral (sin Alertas, que va en la campanita).</summary>
    public ObservableCollection<ModuleViewModel> MenuModules { get; }

    /// <summary>Selección del menú: vacía mientras se ve una pantalla que no está en el menú (Alertas).</summary>
    public ModuleViewModel? MenuSelection
    {
        get => MenuModules.Contains(SelectedModule) ? SelectedModule : null;
        set
        {
            if (value is not null && !value.IsLocked)
            {
                SelectedModule = value;
            }
            else
            {
                // Una entrada bloqueada por la guía no se abre: la selección vuelve a la de antes.
                OnPropertyChanged();
            }
        }
    }

    public ModuleViewModel? AlertasModule { get; }

    public bool HasBell => AlertasModule is not null;

    public AlertasViewModel? Alertas { get; }

    public int AlertCount => Alertas?.Rows.Count ?? 0;

    public bool HasAlerts => AlertCount > 0;

    public string AlertTip => AlertCount switch
    {
        0 => "Alertas: todo en orden",
        1 => "Alertas: 1 cosa por revisar",
        var n => $"Alertas: {n} cosas por revisar",
    };

    /// <summary>El aviso de privacidad siempre a la mano: el de su comunidad o, sin comunidad, el de SINAGUA.</summary>
    [RelayCommand]
    private void OpenPrivacy() => Services.LegalLinks.Open(Session.CommunityId is { } id
        ? Services.LegalLinks.Comunidad(id)
        : Services.LegalLinks.Plataforma);

    /// <summary>Foto de la cuenta para el círculo de abajo del menú (si no hay, salen las iniciales).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatarPhoto))]
    private Avalonia.Media.Imaging.Bitmap? _avatarPhoto;

    public bool HasAvatarPhoto => AvatarPhoto is not null;

    [RelayCommand]
    private void OpenPerfil()
    {
        if (Modules.FirstOrDefault(m => m.Title == ModuleViewModel.PerfilKey) is { } perfil)
        {
            SelectedModule = perfil;
        }
    }

    [RelayCommand]
    private void OpenAlertas()
    {
        if (AlertasModule is not null && !AlertasModule.IsLocked)
        {
            SelectedModule = AlertasModule;
        }
    }

    private ViewModelBase? Page(string title)
    {
        if (!_pageCache.TryGetValue(title, out var page))
        {
            page = _pages?.Invoke(title, Session);
            _pageCache[title] = page;

            // Al guardar «Cómo se cobra» se abre el resto del menú y empieza el recorrido.
            if (page is CuotasViewModel cuotas)
            {
                cuotas.Ajustes.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(AjustesViewModel.NeedsSetup))
                    {
                        _ = Guide.CheckSetupAsync();
                    }
                };
            }
        }

        return page;
    }

    /// <summary>Al cerrar la sesión se cierran también sus pantallas (dejan de recargarse solas).</summary>
    protected override void Dispose(bool disposing)
    {
        foreach (var page in _pageCache.Values)
        {
            page?.Dispose();
        }

        _pageCache.Clear();
        Guide.Dispose();
    }

    /// <summary>Pantalla del módulo elegido; los que aún no existen muestran su descripción.</summary>
    public ViewModelBase CurrentContent
    {
        get
        {
            return Page(SelectedModule.Title) ?? SelectedModule;
        }
    }

    public UserSession Session { get; }

    public ThemeViewModel Theme { get; }

    public string Initials => Initial.Of(Session.Name);

    public string CommunityName => Session.CommunityName ?? "Todas las comunidades";

    public string UserName => Session.Name;

    public string Subtitle => Session.CommunityName is null ? RoleLabel : $"{RoleLabel} · {Session.CommunityName}";

    public bool IsSuperAdminPanel => Session.Panel == Panels.SuperAdmin;

    public bool IsAdminPanel => Session.Panel == Panels.Admin;

    public bool IsCobradorPanel => Session.Panel == Panels.Cobrador;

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
        if (Modules.FirstOrDefault(m => m.Title == key) is not { } module || module.IsLocked)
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
