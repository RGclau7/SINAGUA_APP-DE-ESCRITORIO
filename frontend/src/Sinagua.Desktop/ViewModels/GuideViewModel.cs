using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>En qué va la guía de primera vez.</summary>
public enum GuidePhase
{
    /// <summary>Sin guía: ya se vio o no aplica (superadministrador).</summary>
    Off,

    /// <summary>Paso obligatorio: decir cómo se cobra. Lo demás queda bloqueado.</summary>
    Setup,

    /// <summary>Recorrido con globos por cada herramienta.</summary>
    Tour,
}

/// <summary>
/// Un globo del recorrido. <paramref name="Target"/> es la entrada del menú (o "campanita" / "ayuda")
/// que se señala; si <paramref name="ClickToContinue"/>, el globo pide hacer clic ahí para seguir.
/// </summary>
public record GuideStep(string Target, string Title, string Text, bool ClickToContinue = true);

/// <summary>
/// Guía de primera vez (onboarding). Al entrar el administrador de una comunidad que todavía no dice
/// cómo se cobra, solo se puede usar «Cómo se cobra». Al guardarlo, un recorrido con globos va
/// señalando dónde hacer clic para conocer cada herramienta. Se ve una vez por cuenta y comunidad;
/// el botón de ayuda de arriba la vuelve a abrir.
/// </summary>
public partial class GuideViewModel : ViewModelBase
{
    public const string BellTarget = "campanita";
    public const string HelpTarget = "ayuda";

    private static readonly Dictionary<string, (string Title, string Text)> Texts = new()
    {
        [ModuleViewModel.SuperAdminsKey] = ("Superadministradores", "Quiénes más administran SINAGUA. Con «Agregar superadministrador» da de alta a otra persona: le llega un PIN por correo para activar su cuenta."),
        [ModuleViewModel.SuperBitacoraKey] = ("Bitácora de superadministradores", "Lo que hicieron los superadministradores: altas de comunidades y de otros superadministradores, cambios y entradas. Lo de dentro de cada comunidad no sale aquí."),
        [ModuleViewModel.CommunitiesKey] = ("Comunidades", "Aquí están todas las comunidades. Haga clic en una para ver sus datos y estadísticas. Con los 3 puntos cambia el administrador o la activa y desactiva. «Comparar comunidades» las pone lado a lado."),
        [ModuleViewModel.HomeKey] = ("Inicio", "Aquí ve el mes con los días de cobro marcados y, si es administrador, cuánto dinero tiene la comunidad."),
        [ModuleViewModel.PadronKey] = ("Registro", "Aquí registra a cada familia con su titular (quien paga el agua), su paquete y su casa. En la columna Estado ve si está al día o si debe."),
        [ModuleViewModel.CuotasKey] = ("Cuotas y paquetes", "Aquí quedó guardado cómo se cobra: los días de pago, la multa y la cuota de cada paquete. Lo puede cambiar cuando quiera."),
        [ModuleViewModel.CobranzaKey] = ("Cobranza", "Aquí busca al titular, marca los meses que paga y entrega el recibo. Con el filtro «Deben» ve quién está atrasado."),
        [ModuleViewModel.DineroKey] = ("Dinero", "Entradas además de las cuotas (baños, salón…) y salidas con su comprobante. Cada fondo lleva su saldo."),
        [ModuleViewModel.PaginaWebKey] = ("Página web", "Aquí decide si su comunidad aparece en la página pública, con su foto y su ubicación. Solo se ven totales."),
        [ModuleViewModel.AutorizacionesKey] = ("Autorizaciones", "Si un cobrador necesita registrar una salida más grande que el tope, aquí le genera un código."),
        [ModuleViewModel.EntregasKey] = ("Entregas y cortes", "Lo que cada quien cobró y entrega al encargado. El corte se puede imprimir."),
        [ModuleViewModel.ReportesKey] = ("Reportes", "Resumen del periodo, adeudos, gastos e ingresos, listos para guardar en PDF."),
        [ModuleViewModel.AuditKey] = ("Bitácora", "Quién hizo qué y cuándo. Nada se borra: lo anulado queda con su motivo."),
        [ModuleViewModel.UsersKey] = ("Usuarios y permisos", "Las cuentas de cobradores y administradores. Cada quien activa su cuenta desde su correo."),
    };

    private readonly AjustesDirectory? _ajustes;
    private readonly UserSession _session;
    private readonly PreferencesStore _preferences;
    private readonly bool _hasBell;
    private bool _checking;

    /// <summary>La pantalla abierta ahora (al entrar, la primera del menú).</summary>
    private string? _open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsTour))]
    private GuidePhase _phase;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(StepLabel), nameof(IsFirst), nameof(IsLast), nameof(NextLabel), nameof(Instruction), nameof(CanGoNext))]
    private int _index;

    /// <summary>Ya hizo clic donde señala el globo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Instruction), nameof(CanGoNext))]
    private bool _visited;

    public GuideViewModel(IEnumerable<ModuleViewModel> modules, AjustesDirectory? ajustes, UserSession session,
        PreferencesStore preferences, SyncService? sync = null)
    {
        _ajustes = ajustes;
        _session = session;
        _preferences = preferences;
        var list = modules.ToList();
        _open = list.FirstOrDefault()?.Title;
        _hasBell = list.Any(m => m.Title == ModuleViewModel.AlertasKey);
        Steps = BuildSteps(list);
        if (sync is not null)
        {
            // Primera vez en el equipo: los ajustes llegan con la primera sincronización.
            ReloadOnSync(sync, CheckSetupAsync);
        }
    }

    /// <summary>Cambió la fase o el paso (la vista vuelve a colocar el globo).</summary>
    public event EventHandler? Changed;

    /// <summary>La guía pide ir a un módulo (al bloquear el menú, se abre «Cómo se cobra»).</summary>
    public event EventHandler<string>? NavigationRequested;

    public IReadOnlyList<GuideStep> Steps { get; }

    public bool IsSetup => Phase == GuidePhase.Setup;

    public bool IsTour => Phase == GuidePhase.Tour;

    public GuideStep Current => Steps[Math.Clamp(Index, 0, Steps.Count - 1)];

    public string StepLabel => $"Paso {Index + 1} de {Steps.Count}";

    public bool IsFirst => Index == 0;

    public bool IsLast => Index >= Steps.Count - 1;

    public string NextLabel => IsLast ? "Terminar" : "Siguiente";

    public bool CanGoNext => Visited || !Current.ClickToContinue;

    /// <summary>Lo que se pide en el globo: dónde hacer clic o que ya puede seguir.</summary>
    public string Instruction => !Current.ClickToContinue
        ? ""
        : Visited
            ? "¡Bien! Pulse Siguiente para seguir."
            : Current.Target switch
            {
                BellTarget => "Haga clic en la campanita, arriba a la derecha.",
                _ => $"Haga clic en «{Current.Title}», en el menú de la izquierda.",
            };

    private string DoneKey => $"{_session.UserId}:{_session.CommunityId}";

    /// <summary>El administrador de una comunidad es quien dice cómo se cobra.</summary>
    private bool CanSetUp => _session.Panel == Panels.Admin && _ajustes is not null;

    private bool AlreadySeen => _preferences.Load().GuidesDone?.Contains(DoneKey) == true;

    private IReadOnlyList<GuideStep> BuildSteps(List<ModuleViewModel> modules)
    {
        var steps = new List<GuideStep>();
        foreach (var m in modules.Where(m => m.InMenu))
        {
            var (title, text) = Texts.TryGetValue(m.Title, out var t) ? t : (m.Title, m.Description);
            steps.Add(new GuideStep(m.Title, title, text));
        }

        if (_hasBell)
        {
            steps.Add(new GuideStep(BellTarget, "Alertas", "La campanita le avisa lo que hay que revisar: diferencias en entregas, comprobantes que faltan…"));
        }

        steps.Add(new GuideStep(HelpTarget, "¡Listo!", "Ya conoce las herramientas. Si quiere ver esta guía otra vez, pulse este botón de ayuda.", ClickToContinue: false));
        return steps;
    }

    /// <summary>Al entrar: si falta decir cómo se cobra, se bloquea lo demás; si no, recorrido (una vez).</summary>
    public async Task StartAsync()
    {
        if (_session.Panel == Panels.SuperAdmin)
        {
            Phase = GuidePhase.Off;
            return;
        }

        if (CanSetUp && await NeedsSetupAsync())
        {
            EnterSetup();
            return;
        }

        if (!AlreadySeen)
        {
            StartTour();
        }
    }

    /// <summary>Después de guardar «Cómo se cobra» (o de sincronizar): si ya está, se abre el recorrido.</summary>
    public async Task CheckSetupAsync()
    {
        if (_checking || !CanSetUp)
        {
            return;
        }

        _checking = true;
        try
        {
            var needs = await NeedsSetupAsync();
            if (Phase == GuidePhase.Setup && !needs)
            {
                StartTour();
            }
            else if (Phase != GuidePhase.Setup && needs)
            {
                // Se desconfiguró (por ejemplo, un paquete nuevo sin cuota): vuelve el paso obligatorio.
                EnterSetup();
            }
        }
        finally
        {
            _checking = false;
        }
    }

    private async Task<bool> NeedsSetupAsync() => AjustesDirectory.NeedsSetup(await _ajustes!.GetAsync());

    private void EnterSetup()
    {
        Phase = GuidePhase.Setup;
        NavigationRequested?.Invoke(this, ModuleViewModel.CuotasKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Si el globo señala la pantalla que ya está abierta, no hace falta volver a darle clic.</summary>
    private bool TargetIsOpen()
    {
        var target = Current.Target == BellTarget ? ModuleViewModel.AlertasKey : Current.Target;
        return target == _open;
    }

    private void StartTour()
    {
        Index = 0;
        Visited = TargetIsOpen();
        Phase = GuidePhase.Tour;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Se abrió una pantalla: si es la que señala el globo, ya puede seguir.</summary>
    public void OnModuleSelected(string key)
    {
        _open = key;
        if (Phase == GuidePhase.Tour && TargetIsOpen())
        {
            Visited = true;
        }
    }

    [RelayCommand]
    private void Next()
    {
        if (!CanGoNext)
        {
            return;
        }

        if (IsLast)
        {
            Finish();
            return;
        }

        Index++;
        Visited = TargetIsOpen();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Back()
    {
        if (Index == 0)
        {
            return;
        }

        Index--;
        Visited = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Terminar el recorrido (no el paso de cómo se cobra, que es obligatorio).</summary>
    [RelayCommand]
    private void Finish()
    {
        if (Phase != GuidePhase.Tour)
        {
            return;
        }

        Phase = GuidePhase.Off;
        var key = DoneKey;
        _preferences.Update(p => p with { GuidesDone = [.. (p.GuidesDone ?? []).Where(k => k != key), key] });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Botón de ayuda: volver a ver el recorrido.</summary>
    [RelayCommand]
    private void Restart()
    {
        if (Phase == GuidePhase.Setup)
        {
            NavigationRequested?.Invoke(this, ModuleViewModel.CuotasKey);
            return;
        }

        StartTour();
    }
}
