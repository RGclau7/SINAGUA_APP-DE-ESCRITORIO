using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sinagua.Desktop.ViewModels;

public partial class ShellViewModel : ViewModelBase
{
    [ObservableProperty]
    private ModuleViewModel _selectedModule;

    public ShellViewModel(string userName, ConnectionStatusViewModel connection)
    {
        UserName = userName;
        Connection = connection;
        _selectedModule = Modules[0];
    }

    public string UserName { get; }

    public ConnectionStatusViewModel Connection { get; }

    public ObservableCollection<ModuleViewModel> Modules { get; } =
    [
        new("Inicio", "M12", "Resumen de ingresos, egresos y saldo del periodo."),
        new("Padrón", "M4", "Habitantes, familias y viviendas."),
        new("Cuotas y cargos", "M5", "Periodos, cuotas vigentes y generación de cargos por familia."),
        new("Cobradores", "M6", "Cobradores y asignación de viviendas."),
        new("Cobranza", "M7", "Pagos, recibos con folio, adeudos y multas."),
        new("Baños comunitarios", "M8", "Ingresos por turno o jornada."),
        new("Gastos", "M9", "Gastos por categoría con comprobante."),
        new("Entregas y cortes", "M10", "Entregas al encargado y corte por cobrador."),
        new("Alertas", "M11", "Diferencias de conciliación y comprobantes faltantes."),
        new("Reportes", "M12", "Reportes por periodo, cobrador y rubro en PDF."),
        new("Bitácora", "M3", "Quién hizo qué y cuándo; anulaciones con motivo."),
        new("Usuarios y permisos", "M2", "Cuentas, roles y permisos."),
    ];
}
