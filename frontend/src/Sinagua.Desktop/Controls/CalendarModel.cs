using System;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sinagua.Desktop.Controls;

public enum CalendarSelection
{
    /// <summary>Un solo día.</summary>
    Single,

    /// <summary>Del primer al último día (dos clics).</summary>
    Range,
}

/// <summary>Un día del calendario (42 por mes: 6 semanas de lunes a domingo).</summary>
public partial class DayCell : ObservableObject
{
    public DayCell(DateOnly date) => Date = date;

    public DateOnly Date { get; }

    public string Text => Date.Day.ToString(CultureInfo.InvariantCulture);

    public string AccessibleName => Date.ToString("dddd d 'de' MMMM 'de' yyyy", CalendarModel.Es);

    [ObservableProperty] private bool _isOtherMonth;
    [ObservableProperty] private bool _isToday;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInRange;
    [ObservableProperty] private bool _isFocused;
}

/// <summary>
/// Lógica del calendario, sin interfaz: mes visible, selección de un día o un rango, el día de
/// hoy y el día con foco del teclado. La usan MonthCalendar, DateRangePicker y DateField.
/// </summary>
public partial class CalendarModel : ObservableObject
{
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-MX");

    public static readonly string[] WeekDays = ["L", "M", "M", "J", "V", "S", "D"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthTitle))]
    private DateOnly _month;

    [ObservableProperty] private DateOnly? _start;
    [ObservableProperty] private DateOnly? _end;
    [ObservableProperty] private DateOnly _focus;

    public CalendarModel(CalendarSelection mode = CalendarSelection.Range, DateOnly? today = null)
    {
        Mode = mode;
        Today = today ?? DateOnly.FromDateTime(DateTime.Today);
        _focus = Today;
        _month = FirstOfMonth(Today);
        for (var i = 0; i < 42; i++)
        {
            Days.Add(new DayCell(Today));
        }
        Rebuild();
    }

    public CalendarSelection Mode { get; }

    public DateOnly Today { get; }

    public ObservableCollection<DayCell> Days { get; } = [];

    /// <summary>"Octubre 2026".</summary>
    public string MonthTitle
    {
        get
        {
            var text = Month.ToString("MMMM yyyy", Es);
            return char.ToUpper(text[0], Es) + text[1..];
        }
    }

    /// <summary>True cuando falta el segundo clic del rango.</summary>
    public bool IsPickingEnd => Mode == CalendarSelection.Range && Start is not null && End is null;

    public void Show(DateOnly? start, DateOnly? end)
    {
        Start = start;
        End = Mode == CalendarSelection.Single ? start : end;
        Focus = start ?? Today;
        Month = FirstOfMonth(Focus);
        Rebuild();
    }

    public void PreviousMonth() => GoToMonth(Month.AddMonths(-1));

    public void NextMonth() => GoToMonth(Month.AddMonths(1));

    /// <summary>Mueve el foco del teclado (flechas: ±1 día, ±7 días; RePág/AvPág: ±1 mes).</summary>
    public void MoveFocus(int days)
    {
        Focus = Focus.AddDays(days);
        if (FirstOfMonth(Focus) != Month)
        {
            Month = FirstOfMonth(Focus);
        }
        Rebuild();
    }

    public void MoveFocusMonths(int months)
    {
        Focus = Focus.AddMonths(months);
        Month = FirstOfMonth(Focus);
        Rebuild();
    }

    /// <summary>Elige un día. Devuelve true cuando la selección quedó completa.</summary>
    public bool Pick(DateOnly date)
    {
        Focus = date;
        bool complete;
        if (Mode == CalendarSelection.Single)
        {
            Start = End = date;
            complete = true;
        }
        else if (Start is null || End is not null)
        {
            Start = date;
            End = null;
            complete = false;
        }
        else
        {
            var first = Start.Value;
            (Start, End) = date < first ? (date, first) : (first, date);
            complete = true;
        }

        if (FirstOfMonth(date) != Month)
        {
            Month = FirstOfMonth(date);
        }
        Rebuild();
        OnPropertyChanged(nameof(IsPickingEnd));
        return complete;
    }

    public void Clear()
    {
        Start = End = null;
        Rebuild();
        OnPropertyChanged(nameof(IsPickingEnd));
    }

    private void GoToMonth(DateOnly month)
    {
        Month = FirstOfMonth(month);
        Focus = new DateOnly(Month.Year, Month.Month, Math.Min(Focus.Day, DateTime.DaysInMonth(Month.Year, Month.Month)));
        Rebuild();
    }

    private void Rebuild()
    {
        // Las semanas empiezan en lunes.
        var offset = ((int)Month.DayOfWeek + 6) % 7;
        var first = Month.AddDays(-offset);
        for (var i = 0; i < 42; i++)
        {
            var date = first.AddDays(i);
            var cell = new DayCell(date)
            {
                IsOtherMonth = date.Month != Month.Month,
                IsToday = date == Today,
                IsSelected = date == Start || date == End,
                IsInRange = Start is { } s && End is { } e && date > s && date < e,
                IsFocused = date == Focus,
            };
            if (Days[i].Date != date || Days[i].IsSelected != cell.IsSelected || Days[i].IsInRange != cell.IsInRange
                || Days[i].IsFocused != cell.IsFocused || Days[i].IsToday != cell.IsToday || Days[i].IsOtherMonth != cell.IsOtherMonth)
            {
                Days[i] = cell;
            }
        }
    }

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);
}
