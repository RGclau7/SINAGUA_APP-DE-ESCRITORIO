using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sinagua.Desktop.Controls;

/// <summary>
/// Bloque de un formulario: tarjeta con ícono y título en mayúsculas pequeñas, y debajo los campos
/// (cada uno con su etiqueta arriba). Es el estilo del alta de superadministradores, que se usa en
/// todos los formularios para que se vean iguales.
/// <code>
/// &lt;c:FormSection Title="DATOS" Icon="{StaticResource IconPerson}"&gt;
///   &lt;StackPanel Spacing="10"&gt;…campos…&lt;/StackPanel&gt;
/// &lt;/c:FormSection&gt;
/// </code>
/// </summary>
public class FormSection : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<FormSection, string?>(nameof(Title));
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<FormSection, Geometry?>(nameof(Icon));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
}
