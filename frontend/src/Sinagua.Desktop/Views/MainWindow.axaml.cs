using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Sinagua.Core.Auth;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer? _idleTimer;

    public MainWindow()
    {
        InitializeComponent();
#if DEBUG
        this.AttachDevTools();
#endif
    }

    /// <summary>Ctrl+B (Cmd+B en Mac) muestra u oculta el menú lateral.</summary>
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        var modifier = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (e.Key == Key.B && modifier && DataContext is MainViewModel { CurrentPage: ShellViewModel shell })
        {
            shell.ToggleSidebarCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>Cualquier tecla o movimiento cuenta como actividad; sin ella 30 min, se cierra la sesión.</summary>
    public MainWindow(AuthService auth) : this()
    {
        AddHandler(KeyDownEvent, (_, _) => auth.TouchActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, _) => auth.TouchActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => auth.TouchActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);

        _idleTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, async (_, _) => await auth.CheckIdleAsync());
        _idleTimer.Start();
        Closed += (_, _) => _idleTimer.Stop();
    }
}
