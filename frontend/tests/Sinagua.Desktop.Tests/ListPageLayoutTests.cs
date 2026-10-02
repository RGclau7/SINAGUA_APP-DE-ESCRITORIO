using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Desktop.Controls;

namespace Sinagua.Desktop.Tests;

/// <summary>Componente reutilizable: tabla + botón "+" + panel con formulario.</summary>
public class ListPageLayoutTests
{
    [AvaloniaFact]
    public void Plus_opens_and_escape_or_close_shuts_the_panel()
    {
        var open = false;
        var layout = new ListPageLayout
        {
            Table = new TextBlock { Text = "tabla" },
            Form = new TextBox(),
            AddLabel = "Agregar familia",
        };
        layout.AddCommand = new RelayCommand(() => layout.IsFormOpen = open = true);
        layout.CloseCommand = new RelayCommand(() => layout.IsFormOpen = open = false);
        var window = new Window { Content = layout, Width = 1000, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var add = layout.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_Add");
        Assert.Equal("Agregar familia", ToolTip.GetTip(add));
        add.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(open);
        Assert.True(layout.Classes.Contains(":open") || ((IPseudoClasses)layout.Classes).Contains(":open"));
        Assert.False(add.IsVisible); // con el panel abierto no se muestra el "+"

        layout.Focus();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(open);
        Assert.True(add.IsVisible);
    }
}
