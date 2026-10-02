using System.Collections.Generic;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Entrada del menú. Por ahora cada módulo muestra solo su descripción.</summary>
public class ModuleViewModel(string title, string milestone, string description, params string[] panels) : ViewModelBase
{
    public const string UsersKey = "Usuarios y permisos";

    public string Title { get; } = title;

    public string Milestone { get; } = milestone;

    public string Description { get; } = description;

    /// <summary>Paneles (roles) que ven este módulo.</summary>
    public IReadOnlyCollection<string> Panels { get; } = panels;
}
