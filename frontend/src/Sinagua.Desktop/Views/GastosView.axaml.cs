using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class GastosView : UserControl
{
    public GastosView()
    {
        InitializeComponent();
    }

    /// <summary>Elige la foto o el PDF del comprobante.</summary>
    private async void OnPickComprobante(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GastosViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Comprobante del gasto",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Foto o PDF") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.pdf"] }],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                await vm.UseComprobanteAsync(path);
            }
        }
        catch (Exception ex)
        {
            vm.Message = $"No se pudo usar ese archivo: {ex.Message}";
        }
    }
}
