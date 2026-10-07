using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sinagua.Desktop.Services;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Views;

public partial class ReciboCard : UserControl
{
    public ReciboCard()
    {
        InitializeComponent();
    }

    /// <summary>Guarda el recibo en PDF donde la persona elija.</summary>
    private async void OnSavePdf(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReciboViewModel recibo || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Guardar recibo",
                SuggestedFileName = ReciboPdf.FileName(recibo.Recibo),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenWriteAsync();
            var bytes = ReciboPdf.Create(recibo.Recibo, recibo.Community);
            await stream.WriteAsync(bytes);
            Status($"Recibo guardado: {file.Name}");
        }
        catch (Exception ex)
        {
            Status($"No se pudo guardar el recibo: {ex.Message}");
        }
    }

    /// <summary>Abre el PDF en el visor del equipo, desde donde se imprime.</summary>
    private void OnPrint(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReciboViewModel recibo)
        {
            return;
        }

        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "SINAGUA");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, ReciboPdf.FileName(recibo.Recibo));
            File.WriteAllBytes(path, ReciboPdf.Create(recibo.Recibo, recibo.Community));
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Status("Se abrió el recibo; imprímalo desde el visor (Cmd+P o Ctrl+P).");
        }
        catch (Exception ex)
        {
            Status($"No se pudo abrir el recibo: {ex.Message}");
        }
    }

    private void Status(string text)
    {
        if (this.FindControl<TextBlock>("PdfStatus") is { } status)
        {
            status.Text = text;
            status.IsVisible = true;
        }
    }
}
