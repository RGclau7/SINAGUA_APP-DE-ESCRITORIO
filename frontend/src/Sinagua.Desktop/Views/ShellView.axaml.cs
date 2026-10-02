using Avalonia;
using Avalonia.Controls;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is ShellViewModel vm && TopLevel.GetTopLevel(this) is { } top)
        {
            vm.ApplyDefaultForWidth(top.Bounds.Width > 0 ? top.Bounds.Width : top.ClientSize.Width);
        }
    }
}
