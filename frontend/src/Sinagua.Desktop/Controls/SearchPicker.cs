using System;
using Avalonia.Controls;
using Avalonia.Input;
using Sinagua.Core.Padron;

namespace Sinagua.Desktop.Controls;

/// <summary>
/// Lista para elegir escribiendo: filtra mientras se teclea, sin importar mayúsculas ni acentos
/// ("jose maria" encuentra "José María"). Al entrar muestra todas las opciones.
/// </summary>
public class SearchPicker : AutoCompleteBox
{
    public SearchPicker()
    {
        FilterMode = AutoCompleteFilterMode.Custom;
        ItemFilter = Matches;
        MinimumPrefixLength = 0;
        MinimumPopulateDelay = TimeSpan.Zero;
        MaxDropDownHeight = 280;
    }

    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    public static bool Matches(string? search, object? item) => PadronDirectory.SearchMatches(search, item?.ToString());

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (!IsDropDownOpen && SelectedItem is null)
        {
            IsDropDownOpen = true;
        }
    }
}
