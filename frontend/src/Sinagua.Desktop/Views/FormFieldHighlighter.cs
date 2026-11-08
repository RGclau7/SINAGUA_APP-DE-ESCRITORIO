using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Sinagua.Desktop.Views;

/// <summary>
/// Resalta (clase "missing") los campos que faltan y enfoca el primero. El resaltado se quita
/// solo en cuanto la persona escribe o elige algo en ese campo.
/// </summary>
public static class FormFieldHighlighter
{
    /// <summary>El campo se reconoce por su Name o, dentro de una lista, por su Tag.</summary>
    private static string? Key(Control c) => c.Name ?? c.Tag as string;

    public static void Mark(Visual root, IReadOnlyList<string> fields)
    {
        if (fields.Count == 0)
        {
            return;
        }

        var controls = root.GetVisualDescendants().OfType<Control>()
            .Where(c => Key(c) is { } k && fields.Contains(k) && c.IsEffectivelyVisible)
            .ToList();
        foreach (var control in controls)
        {
            if (control.Classes.Contains("missing"))
            {
                continue;
            }
            control.Classes.Add("missing");
            void Clear(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == TextBox.TextProperty || e.Property == Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty
                    || e.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty || e.Property.Name == "SelectedDate")
                {
                    control.Classes.Remove("missing");
                    control.PropertyChanged -= Clear;
                }
            }
            control.PropertyChanged += Clear;
        }

        // El primero en el orden de la lista (el de más arriba en el formulario).
        var first = fields.Select(f => controls.FirstOrDefault(c => Key(c) == f)).FirstOrDefault(c => c is not null);
        first?.BringIntoView();
        first?.Focus();
    }
}
