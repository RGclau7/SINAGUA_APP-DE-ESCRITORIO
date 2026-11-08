using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Padron;

namespace Sinagua.Desktop.ViewModels;

public class ViviendaRowViewModel(ViviendaRow row) : PadronRowViewModel(row.Vivienda, row.State, row.Message)
{
    public LocalVivienda Vivienda { get; } = row.Vivienda;

    public string Address => Vivienda.Address;

    public string Details => string.Join(" · ", new[] { Vivienda.Neighborhood, Vivienda.Reference }.Where(t => !string.IsNullOrEmpty(t)));

    public bool HasDetails => Details.Length > 0;

    public IReadOnlyList<string> Familias => row.Familias;

    public string FamiliasLabel => row.Familias.Count == 0 ? "Sin familias" : string.Join(", ", row.Familias);

    public string CountLabel => row.Familias.Count == 1 ? "1 familia" : $"{row.Familias.Count} familias";

    public bool IsShared => row.Familias.Count > 1;
}

/// <summary>Viviendas (domicilios). Una vivienda puede tener varias familias.</summary>
public partial class ViviendasViewModel : PadronListViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(SelectedFamilias))]
    private ViviendaRowViewModel? _selected;

    [ObservableProperty]
    private string _formAddress = "";

    [ObservableProperty]
    private string _formNeighborhood = "";

    [ObservableProperty]
    private string _formReference = "";

    /// <summary>Paquete de la casa: cuántas familias caben y la cuota.</summary>
    [ObservableProperty]
    private PaqueteOption? _formPaquete;

    public ViviendasViewModel(PadronViewModel owner, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, padron, session, connection)
    {
    }

    public ObservableCollection<ViviendaRowViewModel> Rows { get; } = [];

    public ObservableCollection<PaqueteOption> Paquetes { get; } = [];

    private async Task LoadPaquetesAsync(string? current)
    {
        var list = await Padron.ActivePaquetesAsync(current);
        Paquetes.Clear();
        foreach (var p in list)
        {
            Paquetes.Add(p);
        }
        // Casa nueva: hay que escoger un paquete; casa registrada: el suyo.
        FormPaquete = current is null ? null : Paquetes.FirstOrDefault(p => p.Id == current) ?? Paquetes.FirstOrDefault();
    }

    public string FormTitle => Selected is null ? "Nueva vivienda" : Selected.Address;

    public string FormSubtitle => Selected is null
        ? "Registre una casa sin familia todavía. Para registrar una familia use la pestaña Familias."
        : Selected.CountLabel;

    public IReadOnlyList<string> SelectedFamilias => Selected?.Familias ?? [];

    public override string DeactivationHint => "También se darán de baja las familias que viven aquí y sus integrantes. No se borra nada y puede reactivarse.";

    protected override string EntityName => LocalVivienda.Entity;

    protected override PadronRecord? SelectedRecord => Selected?.Vivienda;

    protected override RowState? SelectedState => Selected?.State;

    partial void OnSelectedChanged(ViviendaRowViewModel? value)
    {
        OnSelectionChanged();
        if (value is null)
        {
            return;
        }

        if (!Refreshing)
        {
            OpenForm();
        }

        FormAddress = value.Vivienda.Address;
        FormNeighborhood = value.Vivienda.Neighborhood ?? "";
        FormReference = value.Vivienda.Reference ?? "";
        _ = LoadPaquetesAsync(value.Vivienda.PaqueteId);
    }

    public override async Task RefreshAsync()
    {
        var selectedId = Selected?.Vivienda.Id;
        var result = await Padron.ListViviendasAsync(Session, Search, StatusFilter.Value, Page);

        Refreshing = true;
        Rows.Clear();
        foreach (var row in result.Rows)
        {
            Rows.Add(new ViviendaRowViewModel(row));
        }
        SetPage(result, "viviendas", "registradas");

        if (selectedId is not null && IsFormOpen && Rows.FirstOrDefault(r => r.Vivienda.Id == selectedId) is { } again)
        {
            Selected = again;
        }
        Refreshing = false;
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        FormAddress = "";
        FormNeighborhood = "";
        FormReference = "";
        _ = LoadPaquetesAsync(null);
        OpenForm();
    }

    protected override void CloseForm()
    {
        base.CloseForm();
        Selected = null;
    }

    protected override async Task SaveCoreAsync()
    {
        var check = FormCheck.New()
            .When(FormPaquete is null, "FormPaquete", "Elija el paquete de la casa.")
            .Text(FormAddress, "FormAddress", "Escriba la dirección de la casa.");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        var result = Selected is null
            ? await Padron.CreateViviendaAsync(Session, FormAddress, FormNeighborhood, FormReference, FormPaquete?.Id)
            : await Padron.UpdateViviendaAsync(Session, Selected.Vivienda.Id, FormAddress, FormNeighborhood, FormReference, FormPaquete?.Id);

        await AfterChangeAsync(result, Selected is null ? "Vivienda registrada." : "Cambios guardados.");
    }

    [RelayCommand]
    private async Task AddFamilyAsync()
    {
        if (Selected is { } row)
        {
            var id = row.Vivienda.Id;
            CloseForm();
            await Owner.AddFamilyAtAsync(id);
        }
    }

    protected override string DeactivatedText() => "Vivienda dada de baja.";

    protected override string ActivatedText() => "Vivienda reactivada.";
}
