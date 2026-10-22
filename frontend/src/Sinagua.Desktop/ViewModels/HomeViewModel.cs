using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Gastos;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Un día del calendario de Inicio.</summary>
public record DayCell(string Text, bool IsToday, bool IsPayDay);

/// <summary>Un fondo con su saldo, para el recuadro de dinero.</summary>
public record FondoLine(string Name, string Saldo, bool IsNegative);

/// <summary>
/// Inicio: bienvenida, el mes actual con el día de hoy y los días de cobro marcados,
/// y cuánto dinero tiene la comunidad en total.
/// </summary>
public partial class HomeViewModel : ViewModelBase
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-MX");

    private readonly AjustesDirectory? _ajustes;
    private readonly GastosDirectory? _gastos;
    private readonly UserSession _session;
    private readonly Func<DateTime> _today;

    [ObservableProperty]
    private string _payDayText = "";

    [ObservableProperty]
    private bool _isPayDay = true;

    [ObservableProperty]
    private string _monthTitle = "";

    [ObservableProperty]
    private IReadOnlyList<DayCell> _days = [];

    [ObservableProperty]
    private string _totalDinero = "—";

    [ObservableProperty]
    private bool _canSeeMoney;

    [ObservableProperty]
    private IReadOnlyList<FondoLine> _fondos = [];

    public HomeViewModel(AjustesDirectory? ajustes, GastosDirectory? gastos, UserSession session, SyncService sync, Func<DateTime>? today = null)
    {
        _ajustes = ajustes;
        _gastos = gastos;
        _session = session;
        _today = today ?? (() => DateTime.Today);
        CanSeeMoney = session.Panel == Panels.Admin && gastos is not null;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public string Greeting => $"Bienvenido, {_session.Name.Split(' ')[0]}";

    public string CommunityName => _session.CommunityName ?? "";

    /// <summary>Encabezado de las columnas del calendario (semana de lunes a domingo).</summary>
    public IReadOnlyList<string> WeekDays { get; } = ["L", "M", "M", "J", "V", "S", "D"];

    public async Task RefreshAsync()
    {
        var today = _today().Date;
        IReadOnlyCollection<int> payDays = [];
        if (_ajustes is not null)
        {
            var a = await _ajustes.GetAsync();
            (IsPayDay, PayDayText) = AjustesDirectory.Today(a, today);
            payDays = a.DiasPago;
        }

        BuildMonth(today, payDays);

        if (CanSeeMoney)
        {
            var fondos = await _gastos!.FondosAsync(_session);
            TotalDinero = PadronDirectory.Money(fondos.Sum(f => f.SaldoCents));
            Fondos = [.. fondos.Where(f => f.IsActive || f.SaldoCents != 0)
                .Select(f => new FondoLine(f.Name, PadronDirectory.Money(f.SaldoCents), f.SaldoCents < 0))];
        }
    }

    private void BuildMonth(DateTime today, IReadOnlyCollection<int> payDays)
    {
        var first = new DateTime(today.Year, today.Month, 1);
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        var offset = ((int)first.DayOfWeek + 6) % 7; // lunes = 0
        var cells = new List<DayCell>();
        for (var i = 0; i < offset; i++)
        {
            cells.Add(new DayCell("", false, false));
        }

        for (var d = 1; d <= daysInMonth; d++)
        {
            var date = new DateTime(today.Year, today.Month, d);
            cells.Add(new DayCell(d.ToString(Es), d == today.Day, Calendario.EsDiaDePago(payDays.ToList(), date)));
        }

        Days = cells;
        MonthTitle = Es.TextInfo.ToTitleCase(first.ToString("MMMM yyyy", Es));
    }
}
