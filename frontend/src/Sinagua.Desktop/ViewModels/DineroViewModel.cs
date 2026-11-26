using CommunityToolkit.Mvvm.ComponentModel;

namespace Sinagua.Desktop.ViewModels;

public enum DineroTab
{
    Entradas,
    Salidas,
}

/// <summary>
/// Dinero: lo que entra además de las cuotas (Entradas, antes "Ingresos extras") y lo que se gasta
/// (Salidas, antes "Gastos"), en una sola opción del menú con dos pestañas.
/// </summary>
public partial class DineroViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsEntradas), nameof(IsSalidas))]
    private DineroTab _tab;

    public DineroViewModel(IngresosViewModel entradas, GastosViewModel salidas)
    {
        Entradas = entradas;
        Salidas = salidas;
        entradas.Owner = this;
        salidas.Owner = this;
        OnDispose(entradas.Dispose);
        OnDispose(salidas.Dispose);
    }

    public IngresosViewModel Entradas { get; }

    public GastosViewModel Salidas { get; }

    public ViewModelBase Current => Tab == DineroTab.Salidas ? Salidas : Entradas;

    public bool IsEntradas
    {
        get => Tab == DineroTab.Entradas;
        set => SetTab(value, DineroTab.Entradas, nameof(IsEntradas));
    }

    public bool IsSalidas
    {
        get => Tab == DineroTab.Salidas;
        set => SetTab(value, DineroTab.Salidas, nameof(IsSalidas));
    }

    private void SetTab(bool selected, DineroTab tab, string property)
    {
        if (selected)
        {
            Tab = tab;
        }
        else
        {
            // Una pestaña no se apaga sola: siempre queda una marcada.
            OnPropertyChanged(property);
        }
    }
}
