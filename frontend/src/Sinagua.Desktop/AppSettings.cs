using System;
using System.IO;
using System.Text.Json;

namespace Sinagua.Desktop;

public record AppSettings(string ApiBaseUrl)
{
    /// <summary>Carpeta de datos del equipo (ej. %LOCALAPPDATA%\SINAGUA en Windows).</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SINAGUA");

    public static AppSettings Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var settings = File.Exists(path)
            ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            : null;

        // Permite apuntar a otro servidor sin recompilar.
        var overrideUrl = Environment.GetEnvironmentVariable("SINAGUA_API_URL");

        return new AppSettings(overrideUrl ?? settings?.ApiBaseUrl ?? "http://localhost:8081/api/v1/");
    }
}
