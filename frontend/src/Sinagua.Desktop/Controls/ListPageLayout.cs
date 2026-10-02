using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace Sinagua.Desktop.Controls;

/// <summary>
/// Patrón de las pantallas de registros: tabla a todo lo ancho, botón flotante "+" abajo a la
/// derecha y un panel lateral con el formulario (alta o edición). Se reutiliza en usuarios,
/// comunidades y los módulos que vengan (familias, ingresos, egresos…).
///
/// Uso:
/// <code>
/// &lt;c:ListPageLayout IsFormOpen="{Binding IsFormOpen}" FormTitle="{Binding FormTitle}"
///     AddCommand="{Binding NewCommand}" AddLabel="Agregar usuario" CloseCommand="{Binding CloseFormCommand}"
///     Notice="{Binding Notice}"&gt;
///   &lt;c:ListPageLayout.Toolbar&gt;…búsqueda…&lt;/c:ListPageLayout.Toolbar&gt;
///   &lt;c:ListPageLayout.Table&gt;…tabla…&lt;/c:ListPageLayout.Table&gt;
///   &lt;c:ListPageLayout.Form&gt;…campos…&lt;/c:ListPageLayout.Form&gt;
/// &lt;/c:ListPageLayout&gt;
/// </code>
/// </summary>
public class ListPageLayout : TemplatedControl
{
    public static readonly StyledProperty<object?> ToolbarProperty = AvaloniaProperty.Register<ListPageLayout, object?>(nameof(Toolbar));
    public static readonly StyledProperty<object?> TableProperty = AvaloniaProperty.Register<ListPageLayout, object?>(nameof(Table));
    public static readonly StyledProperty<object?> FormProperty = AvaloniaProperty.Register<ListPageLayout, object?>(nameof(Form));
    public static readonly StyledProperty<object?> FormFooterProperty = AvaloniaProperty.Register<ListPageLayout, object?>(nameof(FormFooter));
    public static readonly StyledProperty<string?> FormTitleProperty = AvaloniaProperty.Register<ListPageLayout, string?>(nameof(FormTitle));
    public static readonly StyledProperty<string?> FormSubtitleProperty = AvaloniaProperty.Register<ListPageLayout, string?>(nameof(FormSubtitle));
    public static readonly StyledProperty<bool> IsFormOpenProperty = AvaloniaProperty.Register<ListPageLayout, bool>(nameof(IsFormOpen));
    public static readonly StyledProperty<ICommand?> AddCommandProperty = AvaloniaProperty.Register<ListPageLayout, ICommand?>(nameof(AddCommand));
    public static readonly StyledProperty<string?> AddLabelProperty = AvaloniaProperty.Register<ListPageLayout, string?>(nameof(AddLabel), "Agregar");
    public static readonly StyledProperty<ICommand?> CloseCommandProperty = AvaloniaProperty.Register<ListPageLayout, ICommand?>(nameof(CloseCommand));
    public static readonly StyledProperty<string?> NoticeProperty = AvaloniaProperty.Register<ListPageLayout, string?>(nameof(Notice));
    public static readonly StyledProperty<double> FormWidthProperty = AvaloniaProperty.Register<ListPageLayout, double>(nameof(FormWidth), 460);

    private Control? _backdrop;

    static ListPageLayout()
    {
        IsFormOpenProperty.Changed.AddClassHandler<ListPageLayout>((page, e) => page.PseudoClasses.Set(":open", e.NewValue is true));
        // Pantallas de solo lectura (como la bitácora) no tienen botón "+".
        AddCommandProperty.Changed.AddClassHandler<ListPageLayout>((page, e) => page.PseudoClasses.Set(":readonly", e.NewValue is null));
    }

    /// <summary>Búsqueda o filtros sobre la tabla.</summary>
    public object? Toolbar { get => GetValue(ToolbarProperty); set => SetValue(ToolbarProperty, value); }

    public object? Table { get => GetValue(TableProperty); set => SetValue(TableProperty, value); }

    /// <summary>Campos del formulario del panel lateral.</summary>
    public object? Form { get => GetValue(FormProperty); set => SetValue(FormProperty, value); }

    /// <summary>Botones del pie del panel (Guardar, Desactivar…).</summary>
    public object? FormFooter { get => GetValue(FormFooterProperty); set => SetValue(FormFooterProperty, value); }

    public string? FormTitle { get => GetValue(FormTitleProperty); set => SetValue(FormTitleProperty, value); }

    public string? FormSubtitle { get => GetValue(FormSubtitleProperty); set => SetValue(FormSubtitleProperty, value); }

    public bool IsFormOpen { get => GetValue(IsFormOpenProperty); set => SetValue(IsFormOpenProperty, value); }

    /// <summary>Lo que hace el botón flotante "+".</summary>
    public ICommand? AddCommand { get => GetValue(AddCommandProperty); set => SetValue(AddCommandProperty, value); }

    /// <summary>Texto del botón "+" (se ve al pasar el ratón y lo leen los lectores de pantalla).</summary>
    public string? AddLabel { get => GetValue(AddLabelProperty); set => SetValue(AddLabelProperty, value); }

    /// <summary>Cierra el panel (botón X, Cancelar, clic fuera o tecla Esc).</summary>
    public ICommand? CloseCommand { get => GetValue(CloseCommandProperty); set => SetValue(CloseCommandProperty, value); }

    /// <summary>Aviso sobre la tabla (por ejemplo, "Usuario registrado").</summary>
    public string? Notice { get => GetValue(NoticeProperty); set => SetValue(NoticeProperty, value); }

    public double FormWidth { get => GetValue(FormWidthProperty); set => SetValue(FormWidthProperty, value); }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_backdrop is not null)
        {
            _backdrop.PointerPressed -= OnBackdropPressed;
        }

        _backdrop = e.NameScope.Find<Control>("PART_Backdrop");
        if (_backdrop is not null)
        {
            _backdrop.PointerPressed += OnBackdropPressed;
        }

        PseudoClasses.Set(":open", IsFormOpen);
        PseudoClasses.Set(":readonly", AddCommand is null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsFormOpen)
        {
            Close();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void OnBackdropPressed(object? sender, PointerPressedEventArgs e) => Close();

    private void Close()
    {
        if (CloseCommand?.CanExecute(null) == true)
        {
            CloseCommand.Execute(null);
        }
    }
}
