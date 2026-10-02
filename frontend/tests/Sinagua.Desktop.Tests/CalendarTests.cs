using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Desktop.Controls;

namespace Sinagua.Desktop.Tests;

/// <summary>Calendario reutilizable: rango, un solo día, teclado y atajos.</summary>
public class CalendarTests
{
    private static readonly DateOnly Today = new(2026, 10, 2);

    [AvaloniaFact]
    public void Month_starts_on_monday_in_spanish_with_today_marked()
    {
        var model = new CalendarModel(today: Today);

        Assert.Equal("Octubre 2026", model.MonthTitle);
        Assert.Equal(42, model.Days.Count);
        Assert.Equal(new DateOnly(2026, 9, 28), model.Days[0].Date); // lunes
        Assert.True(model.Days.Single(d => d.IsToday).Date == Today);
        Assert.True(model.Days[0].IsOtherMonth);
    }

    [AvaloniaFact]
    public void Range_is_two_clicks_in_any_order_and_highlights_days_between()
    {
        var model = new CalendarModel(today: Today);

        Assert.False(model.Pick(new DateOnly(2026, 10, 10)));
        Assert.True(model.IsPickingEnd);
        Assert.True(model.Pick(new DateOnly(2026, 10, 6)));

        Assert.Equal(new DateOnly(2026, 10, 6), model.Start);
        Assert.Equal(new DateOnly(2026, 10, 10), model.End);
        Assert.Equal(3, model.Days.Count(d => d.IsInRange));
        Assert.Equal(2, model.Days.Count(d => d.IsSelected));
    }

    [AvaloniaFact]
    public void Single_mode_picks_one_day()
    {
        var model = new CalendarModel(CalendarSelection.Single, Today);

        Assert.True(model.Pick(Today));
        Assert.Equal(model.Start, model.End);
    }

    [AvaloniaFact]
    public void Keyboard_moves_days_and_months()
    {
        var model = new CalendarModel(today: Today);

        model.MoveFocus(7);
        Assert.Equal(new DateOnly(2026, 10, 9), model.Focus);
        model.MoveFocus(-10);
        Assert.Equal(new DateOnly(2026, 9, 29), model.Focus);
        Assert.Equal("Septiembre 2026", model.MonthTitle);
        model.MoveFocusMonths(2);
        Assert.Equal("Noviembre 2026", model.MonthTitle);
        model.NextMonth();
        Assert.Equal("Diciembre 2026", model.MonthTitle);
    }

    [AvaloniaFact]
    public void Picker_label_is_friendly()
    {
        Assert.Equal("Todas las fechas", DateRangePicker.Describe(null, null, CalendarSelection.Range, "Todas las fechas", Today));
        Assert.Equal("Hoy", DateRangePicker.Describe(Today, Today, CalendarSelection.Range, "", Today));
        Assert.Equal("Ayer", DateRangePicker.Describe(Today.AddDays(-1), Today.AddDays(-1), CalendarSelection.Range, "", Today));
        Assert.Equal("Últimos 7 días", DateRangePicker.Describe(Today.AddDays(-6), Today, CalendarSelection.Range, "", Today));
        Assert.Equal("1 oct – 15 oct", DateRangePicker.Describe(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 15), CalendarSelection.Range, "", Today));
        Assert.Equal("20 dic 2025", DateRangePicker.Describe(new DateOnly(2025, 12, 20), null, CalendarSelection.Single, "", Today));
    }

    [AvaloniaFact]
    public void Picker_applies_shortcuts_and_clear()
    {
        var picker = new DateRangePicker();
        var window = new Window { Content = picker, Width = 400, Height = 200 };
        window.Show();

        picker.Apply(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 15));
        Assert.Equal(new DateOnly(2026, 10, 15), picker.To);
        Assert.Contains("–", picker.Label);

        picker.Apply(null, null);
        Assert.Null(picker.From);
        Assert.Equal("Todas las fechas", picker.Label);

        var single = new DateField();
        window.Content = single;
        single.Apply(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 20));
        Assert.Equal(single.From, single.To);
    }
}
