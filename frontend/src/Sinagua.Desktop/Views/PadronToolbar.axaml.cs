using Avalonia;
using Avalonia.Controls;

namespace Sinagua.Desktop.Views;

public partial class PadronToolbar : UserControl
{
    public static readonly StyledProperty<string?> SearchHintProperty = AvaloniaProperty.Register<PadronToolbar, string?>(nameof(SearchHint), "Buscar");

    public PadronToolbar()
    {
        InitializeComponent();
    }

    /// <summary>Texto de ayuda de la búsqueda (qué se puede buscar en esta pestaña).</summary>
    public string? SearchHint { get => GetValue(SearchHintProperty); set => SetValue(SearchHintProperty, value); }
}
