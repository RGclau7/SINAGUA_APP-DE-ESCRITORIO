using System;
using System.IO;
using System.Text.Json;

namespace Sinagua.Desktop;

/// <summary>Preferencias de este equipo (tema, menú lateral) en preferencias.json.</summary>
public class PreferencesStore(string? path)
{
    /// <param name="SidebarCollapsed">null mientras el usuario no haya elegido.</param>
    /// <param name="GuidesDone">Quién ya vio la guía de primera vez, como "usuario:comunidad".</param>
    public record Preferences(string Theme = "Light", bool? SidebarCollapsed = null, string[]? GuidesDone = null);

    /// <summary>Sin archivo (pruebas): no se guarda nada.</summary>
    public static PreferencesStore InMemory() => new(null);

    public Preferences Load()
    {
        try
        {
            if (path is not null && File.Exists(path))
            {
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new Preferences();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Preferencias dañadas: valores por defecto.
        }

        return new Preferences();
    }

    public void Update(Func<Preferences, Preferences> change)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(change(Load())));
        }
        catch (IOException)
        {
            // No es crítico.
        }
    }
}
