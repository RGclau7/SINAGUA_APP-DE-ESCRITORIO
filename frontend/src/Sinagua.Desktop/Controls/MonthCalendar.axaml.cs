using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Sinagua.Desktop.Controls;

/// <summary>
/// Vista de un mes. Teclado: flechas mueven el día, RePág/AvPág cambian de mes, Inicio va a hoy
/// y Enter o Espacio eligen el día.
/// </summary>
public partial class MonthCalendar : UserControl
{
    public MonthCalendar()
    {
        InitializeComponent();
    }

    /// <summary>Se elige un día; el argumento es true si la selección quedó completa.</summary>
    public event EventHandler<bool>? Picked;

    private CalendarModel? Model => DataContext as CalendarModel;

    public void FocusDay() => Dispatcher.UIThread.Post(() =>
    {
        var button = this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.DataContext is DayCell { IsFocused: true });
        button?.Focus(NavigationMethod.Directional);
    });

    private void OnPrevious(object? sender, RoutedEventArgs e) => Model?.PreviousMonth();

    private void OnNext(object? sender, RoutedEventArgs e) => Model?.NextMonth();

    private void OnDayClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as Control)?.DataContext is DayCell cell)
        {
            Picked?.Invoke(this, model.Pick(cell.Date));
            FocusDay();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left: model.MoveFocus(-1); break;
            case Key.Right: model.MoveFocus(1); break;
            case Key.Up: model.MoveFocus(-7); break;
            case Key.Down: model.MoveFocus(7); break;
            case Key.PageUp: model.MoveFocusMonths(-1); break;
            case Key.PageDown: model.MoveFocusMonths(1); break;
            case Key.Home: model.MoveFocus(model.Today.DayNumber - model.Focus.DayNumber); break;
            case Key.Enter:
            case Key.Space:
                Picked?.Invoke(this, model.Pick(model.Focus));
                break;
            default:
                return;
        }

        e.Handled = true;
        FocusDay();
    }
}
