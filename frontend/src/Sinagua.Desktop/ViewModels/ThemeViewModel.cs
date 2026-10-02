using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sinagua.Desktop.ViewModels;

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Tema claro, oscuro o según el sistema (por defecto). La elección se guarda por equipo
/// en preferencias.json, junto a la base local.
/// </summary>
public partial class ThemeViewModel : ObservableObject
{
    private readonly string? _preferencesPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystem), nameof(IsLight), nameof(IsDark))]
    private ThemeMode _mode;

    /// <param name="preferencesPath">Archivo donde se guarda; null para no guardar (pruebas).</param>
    public ThemeViewModel(string? preferencesPath)
    {
        _preferencesPath = preferencesPath;
        _mode = Load();
        Apply();
    }

    public bool IsSystem
    {
        get => Mode == ThemeMode.System;
        set
        {
            if (value)
            {
                SetMode(ThemeMode.System);
            }
            else
            {
                // Volver a pulsar la opción activa no la desmarca.
                OnPropertyChanged(nameof(IsSystem));
            }
        }
    }

    public bool IsLight
    {
        get => Mode == ThemeMode.Light;
        set
        {
            if (value)
            {
                SetMode(ThemeMode.Light);
            }
            else
            {
                // Volver a pulsar la opción activa no la desmarca.
                OnPropertyChanged(nameof(IsLight));
            }
        }
    }

    public bool IsDark
    {
        get => Mode == ThemeMode.Dark;
        set
        {
            if (value)
            {
                SetMode(ThemeMode.Dark);
            }
            else
            {
                // Volver a pulsar la opción activa no la desmarca.
                OnPropertyChanged(nameof(IsDark));
            }
        }
    }

    [RelayCommand]
    private void SetMode(ThemeMode mode)
    {
        Mode = mode;
        Apply();
        Save();
    }

    private void Apply()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = Mode switch
            {
                ThemeMode.Light => ThemeVariant.Light,
                ThemeMode.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }

    private ThemeMode Load()
    {
        try
        {
            if (_preferencesPath is not null && File.Exists(_preferencesPath))
            {
                var prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_preferencesPath));
                if (Enum.TryParse<ThemeMode>(prefs?.Theme, out var mode))
                {
                    return mode;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Preferencias dañadas: se usa el tema del sistema.
        }

        return ThemeMode.System;
    }

    private void Save()
    {
        if (_preferencesPath is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(_preferencesPath, JsonSerializer.Serialize(new Preferences(Mode.ToString())));
        }
        catch (IOException)
        {
            // No es crítico: la próxima vez arranca según el sistema.
        }
    }

    private record Preferences(string Theme);
}
