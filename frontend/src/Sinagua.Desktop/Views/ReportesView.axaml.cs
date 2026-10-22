using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class ReportesView : UserControl
{
    public ReportesView()
    {
        InitializeComponent();
    }

    /// <summary>Guarda el reporte en PDF donde la persona elija.</summary>
    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReportesViewModel vm || (sender as Control)?.DataContext is not ReporteOpcion opcion
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            if (await vm.PdfAsync(opcion) is not { } report)
            {
                return;
            }
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Guardar reporte",
                SuggestedFileName = report.FileName,
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(report.Pdf);
            vm.Message = $"Reporte guardado: {file.Name}";
        }
        catch (Exception ex)
        {
            vm.Message = $"No se pudo guardar el reporte: {ex.Message}";
        }
    }
}
