using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
    }

    /// <summary>Elige la foto de perfil (o de la identificación) para activar la cuenta.</summary>
    private async void OnPickPhoto(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LoginViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        // async void: si algo falla aquí y no se atrapa, se cierra la app.
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Tu foto o tu identificación",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Foto (JPG o PNG)") { Patterns = ["*.jpg", "*.jpeg", "*.png"] }],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && vm.SetPhoto(path) is { } error)
            {
                FormAlertViewModel.Current.ShowError(error, "PhotoButton");
            }
        }
        catch (Exception ex)
        {
            FormAlertViewModel.Current.ShowError($"No se pudo usar esa foto: {ex.Message}", "PhotoButton");
        }
    }
}
