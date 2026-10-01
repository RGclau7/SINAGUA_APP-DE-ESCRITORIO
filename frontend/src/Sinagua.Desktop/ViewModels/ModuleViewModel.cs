namespace Sinagua.Desktop.ViewModels;

/// <summary>Entrada del menú. En M0 cada módulo muestra solo su descripción.</summary>
public class ModuleViewModel(string title, string milestone, string description) : ViewModelBase
{
    public string Title { get; } = title;

    public string Milestone { get; } = milestone;

    public string Description { get; } = description;
}
