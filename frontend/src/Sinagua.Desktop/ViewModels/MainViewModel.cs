using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Raíz de la ventana: muestra el login y, al entrar, el panel según el rol.</summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly ConnectionStatusViewModel _connection;
    private readonly AuthService _auth;
    private readonly UserDirectory _users;
    private readonly SyncService _sync;
    private readonly ThemeViewModel _theme;
    private readonly PreferencesStore _preferences;
    private readonly ISinaguaApi _api;
    private readonly AuditQuery _audit;
    private readonly PadronDirectory _padron;
    private readonly CuotasDirectory _cuotas;
    private readonly MovementVoider _voider;
    private readonly CobranzaDirectory _cobranza;
    private readonly Sinagua.Core.Comunidad.AjustesDirectory? _ajustes;
    private readonly Sinagua.Core.Ingresos.IngresosDirectory? _ingresos;
    private readonly Sinagua.Core.Gastos.GastosDirectory? _gastos;
    private readonly Sinagua.Core.Entregas.EntregasDirectory? _entregas;
    private readonly Sinagua.Core.Alertas.AlertasDirectory? _alertas;
    private readonly Sinagua.Core.Reportes.ReportesDirectory? _reportes;

    [ObservableProperty]
    private ViewModelBase _currentPage;

    // La pantalla que se deja (por ejemplo, todo el menú al cerrar sesión) se cierra para que
    // no siga trabajando en segundo plano con la sesión anterior.
    partial void OnCurrentPageChanged(ViewModelBase? oldValue, ViewModelBase newValue)
    {
        if (!ReferenceEquals(oldValue, newValue))
        {
            oldValue?.Dispose();
        }
    }

    public MainViewModel(ConnectionStatusViewModel connection, AuthService auth, UserDirectory users, SyncService sync,
        ThemeViewModel theme, PreferencesStore preferences, ISinaguaApi api, AuditQuery audit, PadronDirectory padron,
        CuotasDirectory cuotas, MovementVoider voider, CobranzaDirectory cobranza,
        Sinagua.Core.Comunidad.AjustesDirectory? ajustes = null, Sinagua.Core.Ingresos.IngresosDirectory? ingresos = null,
        Sinagua.Core.Gastos.GastosDirectory? gastos = null, Sinagua.Core.Entregas.EntregasDirectory? entregas = null,
        Sinagua.Core.Alertas.AlertasDirectory? alertas = null,
        Sinagua.Core.Reportes.ReportesDirectory? reportes = null)
    {
        _reportes = reportes;
        _alertas = alertas;
        _entregas = entregas;
        _gastos = gastos;
        _ajustes = ajustes;
        _ingresos = ingresos;
        _cobranza = cobranza;
        _padron = padron;
        _cuotas = cuotas;
        _voider = voider;
        _api = api;
        _audit = audit;
        _theme = theme;
        _preferences = preferences;
        _connection = connection;
        _auth = auth;
        _users = users;
        _sync = sync;
        _currentPage = NewLogin(null);
        _auth.SessionEnded += (_, reason) => Dispatcher.UIThread.Post(() => CurrentPage = NewLogin(Notice(reason)));
    }

    private LoginViewModel NewLogin(string? notice) => new(_auth, OnLoggedIn, _theme, notice);

    private void OnLoggedIn(UserSession session)
    {
        // Aviso de privacidad (y acuerdo del comité si es administrador): hasta aceptarlo no se
        // puede continuar. Con internet lo dice el servidor; sin internet solo entra quien ya lo
        // aceptó antes en este equipo.
        if (session.StartedOffline)
        {
            if (!LegalAccepted(session))
            {
                _ = _auth.LogoutAsync(SessionEndReason.LegalPending);
                return;
            }

            OpenShell(session);
            return;
        }

        if (session.PendingLegal.Count > 0)
        {
            CurrentPage = new LegalConsentViewModel(_api, session, () =>
            {
                _auth.MarkLegalAccepted();
                RememberLegal(session);
                OpenShell(session with { PendingLegal = [] });
            }, () => _auth.LogoutAsync());
            return;
        }

        RememberLegal(session);
        OpenShell(session);
    }

    private bool LegalAccepted(UserSession session)
        => session.Panel == Panels.SuperAdmin || (_preferences.Load().LegalAccepted ?? []).Contains(session.UserId.ToString());

    private void RememberLegal(UserSession session)
    {
        var id = session.UserId.ToString();
        _preferences.Update(p => (p.LegalAccepted ?? []).Contains(id) ? p : p with { LegalAccepted = [.. p.LegalAccepted ?? [], id] });
    }

    private void OpenShell(UserSession session)
    {
        ShellViewModel? shell = null;
        void Go(string key, string? action) => _ = shell?.NavigateAsync(key, async page =>
        {
            if (action == "nuevo" && page is PadronViewModel padron)
            {
                padron.IsFamilias = true;
                await padron.Familias.NewCommand.ExecuteAsync(null);
            }
            else if (page is DineroViewModel dinero && action is "salidas" or "entradas")
            {
                dinero.Tab = action == "salidas" ? DineroTab.Salidas : DineroTab.Entradas;
            }
            else if (page is CobranzaViewModel cobranza && action is "deben" or "todos")
            {
                // "Deudores" en Inicio es la misma Cobranza con el filtro "Deben".
                cobranza.IsCobrar = true;
                cobranza.Cobrar.Filtro = action == "deben" ? CobroFiltro.Deben : CobroFiltro.Todos;
            }
        });

        shell = new ShellViewModel(session, _connection, _auth, _theme, _preferences, (module, s) => module switch
        {
            ModuleViewModel.HomeKey => new HomeViewModel(_ajustes, _gastos, s, _sync),
            ModuleViewModel.ReportesKey when _reportes is not null => new ReportesViewModel(_reportes, s, _sync),
            ModuleViewModel.AlertasKey when _alertas is not null => new AlertasViewModel(_alertas, s, _sync, key => Go(key, key == ModuleViewModel.DineroKey ? "salidas" : null)),
            ModuleViewModel.UsersKey => new UsersViewModel(_users, s, _connection, _sync),
            ModuleViewModel.CommunitiesKey => new CommunitiesViewModel(_api),
            ModuleViewModel.SuperAdminsKey => new SuperAdminsViewModel(_api),
            ModuleViewModel.SuperBitacoraKey => new SuperBitacoraViewModel(_api),
            ModuleViewModel.AutorizacionesKey => new AutorizacionesViewModel(_api),
            ModuleViewModel.PaginaWebKey => new PaginaWebViewModel(_api),
            ModuleViewModel.PerfilKey => Perfil(shell!, s),
            ModuleViewModel.AuditKey => new BitacoraViewModel(_audit, s, _sync),
            ModuleViewModel.PadronKey => new PadronViewModel(_padron, s, _connection, _sync),
            ModuleViewModel.CuotasKey => new CuotasViewModel(_cuotas, _voider, _padron, s, _connection, _sync, _ajustes),
            ModuleViewModel.CobranzaKey => new CobranzaViewModel(_cobranza, _voider, s, _connection, _sync, _ajustes),
            ModuleViewModel.DineroKey when _ingresos is not null && _gastos is not null => new DineroViewModel(
                new IngresosViewModel(_ingresos, _voider, s, _connection, _sync),
                new GastosViewModel(_gastos, _voider, s, _connection, _sync, _api)),
            ModuleViewModel.EntregasKey when _entregas is not null => new EntregasViewModel(_entregas, _voider, s, _connection, _sync),
            _ => null,
        }, _ajustes, _sync);
        CurrentPage = shell;
        _ = LoadAvatarAsync(shell);
        _ = shell.StartGuideAsync();
        _ = _connection.SyncNowCommand.ExecuteAsync(null);
    }

    private static string? Notice(SessionEndReason reason) => reason switch
    {
        SessionEndReason.Idle => "La sesión se cerró tras 30 minutos sin actividad con internet.",
        SessionEndReason.Deactivated => "Su cuenta fue desactivada. Consulte al administrador.",
        SessionEndReason.CommunityInactive => "Tu comunidad está desactivada por ahora. Habla con el superadministrador para volver a activarla.",
        SessionEndReason.Expired => "La sesión expiró; vuelva a iniciar sesión.",
        SessionEndReason.OtherCommunity => "Este equipo pertenece a otra comunidad.",
        SessionEndReason.LegalPending => "Para continuar necesitas aceptar el aviso de privacidad. Entra con internet y te lo mostraremos.",
        _ => null,
    };

    private ProfileViewModel Perfil(ShellViewModel shell, UserSession s)
    {
        var perfil = new ProfileViewModel(_api, s);
        perfil.PhotoLoaded += (_, photo) => shell.AvatarPhoto = photo;
        return perfil;
    }

    /// <summary>La foto de la cuenta para el círculo de abajo del menú; sin internet o sin foto, iniciales.</summary>
    private async Task LoadAvatarAsync(ShellViewModel shell)
    {
        try
        {
            var bytes = await _api.DownloadFotoPerfilAsync();
            using var stream = new System.IO.MemoryStream(bytes);
            shell.AvatarPhoto = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch (Exception)
        {
            // Se quedan las iniciales.
        }
    }
}
