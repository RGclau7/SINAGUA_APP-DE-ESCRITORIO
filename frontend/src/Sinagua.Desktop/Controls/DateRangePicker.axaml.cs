using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace Sinagua.Desktop.Controls;

/// <summary>
/// Campo de fechas con calendario. Modo rango (Desde–Hasta, con atajos como "Últimos 7 días")
/// o una sola fecha (ver DateField). Se reutiliza en filtros y formularios.
/// </summary>
public partial class DateRangePicker : UserControl
{
    public static readonly StyledProperty<DateOnly?> FromProperty =
        AvaloniaProperty.Register<DateRangePicker, DateOnly?>(nameof(From), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<DateOnly?> ToProperty =
        AvaloniaProperty.Register<DateRangePicker, DateOnly?>(nameof(To), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> PlaceholderProperty =
        AvaloniaProperty.Register<DateRangePicker, string>(nameof(Placeholder), "Todas las fechas");

    public static readonly StyledProperty<CalendarSelection> SelectionProperty =
        AvaloniaProperty.Register<DateRangePicker, CalendarSelection>(nameof(Selection), CalendarSelection.Range);

    private CalendarModel _model;

    public DateRangePicker()
    {
        InitializeComponent();
        _model = new CalendarModel(Selection);
        Calendar.DataContext = _model;
        Calendar.Picked += OnPicked;
        UpdateLabel();
    }

    public DateOnly? From { get => GetValue(FromProperty); set => SetValue(FromProperty, value); }

    public DateOnly? To { get => GetValue(ToProperty); set => SetValue(ToProperty, value); }

    public string Placeholder { get => GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }

    public CalendarSelection Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }

    /// <summary>Lo que muestra el campo cerrado (también para pruebas).</summary>
    public string Label => LabelText.Text ?? "";

    public CalendarModel Model => _model;

    /// <summary>Vista del mes dentro de la ventanita (para pruebas y capturas).</summary>
    public MonthCalendar CalendarView => Calendar;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectionProperty)
        {
            _model = new CalendarModel(Selection);
            Calendar.DataContext = _model;
            var range = Selection == CalendarSelection.Range;
            Last7.IsVisible = ThisMonth.IsVisible = LastMonth.IsVisible = AllDates.IsVisible = range;
        }
        if (change.Property == FromProperty || change.Property == ToProperty || change.Property == PlaceholderProperty || change.Property == SelectionProperty)
        {
            UpdateLabel();
        }
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        _model.Show(From, To);
        UpdateHint();
        Calendar.FocusDay();
    }

    private void OnPicked(object? sender, bool complete)
    {
        UpdateHint();
        if (complete)
        {
            Apply(_model.Start, _model.End);
        }
    }

    private void OnShortcut(object? sender, RoutedEventArgs e)
    {
        var today = _model.Today;
        var first = new DateOnly(today.Year, today.Month, 1);
        (DateOnly? from, DateOnly? to) = ((sender as Control)?.Tag as string) switch
        {
            "today" => (today, today),
            "yesterday" => (today.AddDays(-1), today.AddDays(-1)),
            "last7" => (today.AddDays(-6), today),
            "month" => (first, today),
            "lastmonth" => (first.AddMonths(-1), first.AddDays(-1)),
            _ => ((DateOnly?)null, (DateOnly?)null),
        };
        Apply(from, Selection == CalendarSelection.Single ? from : to);
    }

    private void OnClear(object? sender, RoutedEventArgs e) => Apply(null, null);

    /// <summary>Fija la selección y cierra el calendario.</summary>
    public void Apply(DateOnly? from, DateOnly? to)
    {
        From = from;
        To = Selection == CalendarSelection.Single ? from : to;
        Trigger.Flyout?.Hide();
    }

    private void UpdateHint() => Hint.Text = _model.IsPickingEnd
        ? "Ahora elige el último día."
        : Selection == CalendarSelection.Range ? "Elige el primer y el último día." : "Elige un día.";

    private void UpdateLabel()
    {
        LabelText.Text = Describe(From, To, Selection, Placeholder, DateOnly.FromDateTime(DateTime.Today));
        LabelText.Classes.Set("muted", From is null);
    }

    /// <summary>"Hoy", "Ayer", "1 oct – 7 oct", "Desde 3 oct"…</summary>
    public static string Describe(DateOnly? from, DateOnly? to, CalendarSelection selection, string placeholder, DateOnly today)
    {
        var es = CalendarModel.Es;
        string Day(DateOnly d) => d.Year == today.Year ? d.ToString("d MMM", es).TrimEnd('.') : d.ToString("d MMM yyyy", es).Replace(".", "");

        if (from is null && to is null)
        {
            return placeholder;
        }
        if (selection == CalendarSelection.Single || from == to)
        {
            var d = from ?? to!.Value;
            return d == today ? "Hoy" : d == today.AddDays(-1) ? "Ayer" : Day(d);
        }
        if (from is { } f && to is { } t)
        {
            if (t == today && f == today.AddDays(-6))
            {
                return "Últimos 7 días";
            }
            return $"{Day(f)} – {Day(t)}";
        }

        return from is { } only ? $"Desde {Day(only)}" : $"Hasta {Day(to!.Value)}";
    }
}
