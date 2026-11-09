using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Un dato que falta o está mal; <see cref="Field"/> es el nombre del campo en pantalla.</summary>
public sealed record FormIssue(string Text, string? Field = null);

/// <summary>
/// Aviso emergente único de la app: al guardar un formulario con datos faltantes o inválidos,
/// muestra la lista de lo que falta. Al cerrarlo, la ventana enfoca y resalta el primer campo;
/// lo ya escrito no se pierde porque el formulario sigue abierto.
/// </summary>
public partial class FormAlertViewModel : ObservableObject
{
    public static FormAlertViewModel Current { get; } = new();

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _intro = "";

    public ObservableCollection<FormIssue> Issues { get; } = [];

    /// <summary>Botón opcional que resuelve el problema ahí mismo (por ejemplo, "Cambiar a Paquete 3").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction), nameof(CloseText))]
    private string? _actionText;

    private Action? _action;

    public bool HasAction => ActionText is not null;

    public string CloseText => HasAction ? "Cancelar" : "Entendido, lo completo";

    /// <summary>Aviso con una acción para resolverlo (sin cerrar el formulario ni perder lo escrito).</summary>
    public void ShowWithAction(string title, string intro, IReadOnlyList<FormIssue> issues, string? actionText, Action? action)
    {
        Show(title, intro, issues);
        ActionText = action is null ? null : actionText;
        _action = action;
    }

    [RelayCommand]
    private void RunAction()
    {
        var action = _action;
        IsOpen = false;
        ActionText = null;
        _action = null;
        action?.Invoke();
    }

    /// <summary>Se avisa al cerrar, con los campos a resaltar (el primero se enfoca).</summary>
    public event Action<IReadOnlyList<string>>? Closed;

    public void ShowMissing(IReadOnlyList<FormIssue> issues)
        => Show("Falta completar", issues.Count == 1 ? "Para guardar, complete esto:" : "Para guardar, complete lo siguiente:", issues);

    /// <summary>Un error que devolvió el guardado (por ejemplo, un formato no válido).</summary>
    public void ShowError(string? message, string? field = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            Show("Revise antes de guardar", "No se guardó porque:", [new FormIssue(message, field)]);
        }
    }

    private void Show(string title, string intro, IReadOnlyList<FormIssue> issues)
    {
        Title = title;
        Intro = intro;
        ActionText = null;
        _action = null;
        Issues.Clear();
        foreach (var issue in issues)
        {
            Issues.Add(issue);
        }
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        Closed?.Invoke([.. Issues.Select(i => i.Field).OfType<string>()]);
    }
}

/// <summary>
/// Lista de lo que falta en un formulario. Uso:
/// <c>if (FormCheck.New().Require(..., "GivenNames", "El nombre").Warn()) return;</c>
/// </summary>
public sealed class FormCheck
{
    private readonly List<FormIssue> _issues = [];

    public static FormCheck New() => new();

    public IReadOnlyList<FormIssue> Issues => _issues;

    /// <summary>Texto obligatorio.</summary>
    public FormCheck Text(string? value, string field, string label)
        => When(string.IsNullOrWhiteSpace(value), field, label);

    /// <summary>Cualquier condición: si <paramref name="missing"/> es verdadero, se agrega.</summary>
    public FormCheck When(bool missing, string field, string label)
    {
        if (missing)
        {
            _issues.Add(new FormIssue(label, field));
        }
        return this;
    }

    /// <summary>Monto en pesos mayor a cero.</summary>
    public FormCheck Money(string? value, string field, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return When(true, field, label);
        }
        return When(Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(value) is null or <= 0, field, $"{label}: escriba una cantidad en pesos, por ejemplo 150");
    }

    /// <summary>Teléfono de 10 dígitos (vacío permitido si no es obligatorio).</summary>
    public FormCheck Phone(string? value, string field, bool required, string missingText, string wrongText)
    {
        var digits = Sinagua.Core.Users.Registration.NormalizePhone(value ?? "");
        return digits.Length == 0 ? When(required, field, missingText)
            : When(digits.Length != Sinagua.Core.Users.Registration.PhoneDigits, field, wrongText);
    }

    /// <summary>El primer dato que falta (para el recuadro del formulario).</summary>
    public string? First => _issues.Count > 0 ? _issues[0].Text : null;

    /// <summary>Si falta algo, muestra el aviso emergente y devuelve verdadero (no guardar).</summary>
    public bool Warn()
    {
        if (_issues.Count == 0)
        {
            return false;
        }
        FormAlertViewModel.Current.ShowMissing(_issues);
        return true;
    }
}
