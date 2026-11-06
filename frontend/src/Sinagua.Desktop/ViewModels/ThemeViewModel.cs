using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sinagua.Desktop.ViewModels;

public enum ThemeMode
{
    Light,
    Dark,
}

/// <summary>
/// Tema claro (por defecto) u oscuro. La elección se guarda por equipo (PreferencesStore);
/// una preferencia vieja "System" se trata como claro.
/// </summary>
public partial class ThemeViewModel : ObservableObject
{
    private readonly PreferencesStore _preferences;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLight), nameof(IsDark), nameof(ToggleTip))]
    private ThemeMode _mode;

    public ThemeViewModel(PreferencesStore preferences)
    {
        _preferences = preferences;
        _mode = preferences.Load().Theme == nameof(ThemeMode.Dark) ? ThemeMode.Dark : ThemeMode.Light;
        Apply();
    }

    public bool IsLight
    {
        get => Mode == ThemeMode.Light;
        set => Choose(value, ThemeMode.Light, nameof(IsLight));
    }

    public bool IsDark
    {
        get => Mode == ThemeMode.Dark;
        set => Choose(value, ThemeMode.Dark, nameof(IsDark));
    }

    /// <summary>Un solo botón: cambia entre claro y oscuro.</summary>
    [RelayCommand]
    private void Toggle() => SetMode(IsDark ? ThemeMode.Light : ThemeMode.Dark);

    public string ToggleTip => IsDark ? "Cambiar a tema claro" : "Cambiar a tema oscuro";

    [RelayCommand]
    private void SetMode(ThemeMode mode)
    {
        Mode = mode;
        Apply();
        _preferences.Update(p => p with { Theme = mode.ToString() });
    }

    private void Choose(bool value, ThemeMode mode, string property)
    {
        if (value)
        {
            SetMode(mode);
        }
        else
        {
            // Volver a pulsar la opción activa no la desmarca.
            OnPropertyChanged(property);
        }
    }

    private void Apply()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = Mode == ThemeMode.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
    }
}
