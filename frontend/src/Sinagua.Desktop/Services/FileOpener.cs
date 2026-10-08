using System.Diagnostics;

namespace Sinagua.Desktop.Services;

/// <summary>Abre un archivo (PDF, foto) con el programa del equipo: Vista Previa, el visor de Windows…</summary>
public static class FileOpener
{
    public static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
