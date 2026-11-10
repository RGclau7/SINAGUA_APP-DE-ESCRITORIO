using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class ShellView : UserControl
{
    private const double Gap = 14;
    private const double ArrowSize = 10;
    private GuideViewModel? _guide;
    private string? _arrowPath;

    public ShellView()
    {
        InitializeComponent();
        // El globo sigue a su objetivo si la ventana cambia de tamaño o el menú se colapsa.
        LayoutUpdated += (_, _) => PlaceGuide();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_guide is not null)
        {
            _guide.Changed -= OnGuideChanged;
            _guide.PropertyChanged -= OnGuidePropertyChanged;
        }

        _guide = (DataContext as ShellViewModel)?.Guide;
        if (_guide is not null)
        {
            _guide.Changed += OnGuideChanged;
            _guide.PropertyChanged += OnGuidePropertyChanged;
        }
    }

    private void OnGuideChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(PlaceGuide, DispatcherPriority.Background);

    private void OnGuidePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GuideViewModel.Index) or nameof(GuideViewModel.Visited) or nameof(GuideViewModel.Phase))
        {
            Dispatcher.UIThread.Post(PlaceGuide, DispatcherPriority.Background);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is ShellViewModel vm && TopLevel.GetTopLevel(this) is { } top)
        {
            vm.ApplyDefaultForWidth(top.Bounds.Width > 0 ? top.Bounds.Width : top.ClientSize.Width);
        }
    }

    /// <summary>Lo que señala el paso actual: una entrada del menú, la campanita o el botón de ayuda.</summary>
    private Control? Target()
    {
        if (_guide is null || DataContext is not ShellViewModel vm)
        {
            return null;
        }

        return _guide.Current.Target switch
        {
            GuideViewModel.BellTarget => BellButton,
            GuideViewModel.HelpTarget => HelpButton,
            var key => FindModule(vm, key) is { } module ? NavList.ContainerFromItem(module) : null,
        };
    }

    private static ModuleViewModel? FindModule(ShellViewModel vm, string key)
    {
        foreach (var m in vm.MenuModules)
        {
            if (m.Title == key)
            {
                return m;
            }
        }

        return null;
    }

    private void PlaceGuide()
    {
        if (_guide is not { IsTour: true } || Target() is not { IsVisible: true } target
            || target.TranslatePoint(new Point(0, 0), GuideLayer) is not { } origin)
        {
            return;
        }

        var w = target.Bounds.Width;
        var h = target.Bounds.Height;
        var layerW = GuideLayer.Bounds.Width;
        var layerH = GuideLayer.Bounds.Height;
        if (layerW <= 0 || w <= 0)
        {
            return;
        }

        SetIfChanged(GuideRing, origin.X - 4, origin.Y - 4);
        GuideRing.Width = w + 8;
        GuideRing.Height = h + 8;

        var balloonW = GuideBalloon.Bounds.Width > 0 ? GuideBalloon.Bounds.Width : GuideBalloon.Width;
        var balloonH = GuideBalloon.Bounds.Height > 0 ? GuideBalloon.Bounds.Height : 200;

        // Entradas del menú: el globo a la derecha. Botones de arriba: el globo abajo.
        var toRight = origin.X + w + Gap + balloonW < layerW && origin.Y > 60;
        double x, y;
        string arrow;
        if (toRight)
        {
            x = origin.X + w + Gap + 4;
            y = Math.Clamp(origin.Y + h / 2 - 40, 8, Math.Max(8, layerH - balloonH - 8));
            var ay = origin.Y + h / 2;
            arrow = FormattableString.Invariant($"M{x - ArrowSize:0.#},{ay:0.#} L{x + 1:0.#},{ay - ArrowSize:0.#} L{x + 1:0.#},{ay + ArrowSize:0.#} Z");
        }
        else
        {
            x = Math.Clamp(origin.X + w / 2 - balloonW + 40, 8, Math.Max(8, layerW - balloonW - 8));
            y = origin.Y + h + Gap + 4;
            var ax = origin.X + w / 2;
            arrow = FormattableString.Invariant($"M{ax:0.#},{y - ArrowSize:0.#} L{ax - ArrowSize:0.#},{y + 1:0.#} L{ax + ArrowSize:0.#},{y + 1:0.#} Z");
        }

        SetIfChanged(GuideBalloon, x, y);
        if (_arrowPath != arrow)
        {
            _arrowPath = arrow;
            GuideArrow.Data = Geometry.Parse(arrow);
        }
    }

    private static void SetIfChanged(Control c, double x, double y)
    {
        if (Math.Abs(Canvas.GetLeft(c) - x) > 0.5 || double.IsNaN(Canvas.GetLeft(c)))
        {
            Canvas.SetLeft(c, x);
        }

        if (Math.Abs(Canvas.GetTop(c) - y) > 0.5 || double.IsNaN(Canvas.GetTop(c)))
        {
            Canvas.SetTop(c, y);
        }
    }
}
