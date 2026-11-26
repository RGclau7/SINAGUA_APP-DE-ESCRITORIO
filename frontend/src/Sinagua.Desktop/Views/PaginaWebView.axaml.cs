using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class PaginaWebView : UserControl
{
    public PaginaWebView()
    {
        InitializeComponent();
    }

    /// <summary>Elige la foto de portada de la comunidad.</summary>
    private async void OnPickFoto(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PaginaWebViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Foto de portada de la comunidad",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Foto") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp"] }],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                await vm.UseFotoAsync(path);
            }
        }
        catch (Exception ex)
        {
            vm.Error = $"No se pudo usar esa foto: {ex.Message}";
        }
    }
}
