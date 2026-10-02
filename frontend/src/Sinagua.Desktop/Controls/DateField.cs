namespace Sinagua.Desktop.Controls;

/// <summary>
/// Campo para una sola fecha (formularios de pagos, gastos…). Es DateRangePicker en modo de un
/// día: usa From como la fecha elegida.
/// </summary>
public class DateField : DateRangePicker
{
    public DateField()
    {
        Selection = CalendarSelection.Single;
        Placeholder = "Elegir fecha";
    }

}
