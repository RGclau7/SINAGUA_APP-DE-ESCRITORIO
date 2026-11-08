using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Padron;

namespace Sinagua.Desktop.ViewModels;

public class HabitanteRowViewModel(HabitanteRow row) : PadronRowViewModel(row.Habitante, row.State, row.Message)
{
    public LocalHabitante Habitante { get; } = row.Habitante;

    public string Name => Habitante.Name;

    public string Initials => Initial.Of(Habitante.Name);

    public string FamiliaLabel => row.FamiliaName;

    public string ViviendaLabel => row.ViviendaLabel;

    public string Phone => Habitante.Phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "—";

    public bool IsHead => row.IsHead;
}

/// <summary>Habitantes (CDU4 y CDU5): integrantes de las familias; el teléfono es opcional.</summary>
public partial class HabitantesViewModel : PadronListViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle))]
    private HabitanteRowViewModel? _selected;

    [ObservableProperty]
    private string _formGivenNames = "";

    [ObservableProperty]
    private string _formPaternalSurname = "";

    [ObservableProperty]
    private string _formMaternalSurname = "";

    [ObservableProperty]
    private string _formPhone = "";

    [ObservableProperty]
    private PadronOption? _formFamilia;

    public HabitantesViewModel(PadronViewModel owner, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, padron, session, connection)
    {
    }

    public ObservableCollection<HabitanteRowViewModel> Rows { get; } = [];

    public ObservableCollection<PadronOption> Familias { get; } = [];

    public string FormTitle => Selected is null ? "Nuevo integrante" : Selected.Name;

    public string FormSubtitle => Selected is null
        ? "Agregue a una persona a su familia. Los campos con * son obligatorios."
        : Selected.IsHead ? $"Titular de la familia {Selected.FamiliaLabel}" : $"Familia {Selected.FamiliaLabel}";

    protected override string EntityName => LocalHabitante.Entity;

    protected override PadronRecord? SelectedRecord => Selected?.Habitante;

    protected override RowState? SelectedState => Selected?.State;

    partial void OnSelectedChanged(HabitanteRowViewModel? value)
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

        FormGivenNames = value.Habitante.GivenNames;
        FormPaternalSurname = value.Habitante.PaternalSurname;
        FormMaternalSurname = value.Habitante.MaternalSurname ?? "";
        FormPhone = value.Habitante.Phone ?? "";
        _ = LoadFamiliasAsync(value.Habitante.FamiliaId, value.FamiliaLabel);
    }

    /// <summary>Familias activas para elegir (más la actual, aunque esté de baja).</summary>
    private async Task LoadFamiliasAsync(Guid? selectId = null, string? label = null)
    {
        Familias.Clear();
        foreach (var familia in await Padron.ActiveFamiliasAsync())
        {
            Familias.Add(familia);
        }
        if (selectId is { } id && Familias.All(f => f.Id != id))
        {
            Familias.Insert(0, new PadronOption(id, $"{label} (de baja)"));
        }
        FormFamilia = selectId is null ? null : Familias.FirstOrDefault(f => f.Id == selectId);
    }

    public override async Task RefreshAsync()
    {
        var selectedId = Selected?.Habitante.Id;
        var result = await Padron.ListHabitantesAsync(Session, Search, StatusFilter.Value, Page);

        Refreshing = true;
        Rows.Clear();
        foreach (var row in result.Rows)
        {
            Rows.Add(new HabitanteRowViewModel(row));
        }
        SetPage(result, "habitantes", "registrados");

        if (selectedId is not null && IsFormOpen && Rows.FirstOrDefault(r => r.Habitante.Id == selectedId) is { } again)
        {
            Selected = again;
        }
        Refreshing = false;
    }

    [RelayCommand]
    private Task NewAsync() => NewForFamiliaAsync(null);

    public async Task NewForFamiliaAsync(Guid? familiaId)
    {
        Selected = null;
        FormGivenNames = "";
        FormPaternalSurname = "";
        FormMaternalSurname = "";
        FormPhone = "";
        await LoadFamiliasAsync(familiaId);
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
            .Text(FormGivenNames, "FormGivenNames", "Escriba el nombre o nombres.")
            .Text(FormPaternalSurname, "FormPaternalSurname", "Escriba el apellido paterno.")
            .Phone(FormPhone, "FormPhone", false, "", "El teléfono debe tener 10 dígitos (o déjelo vacío).")
            .When(FormFamilia is null, "FormFamilia", "Elija la familia del habitante.");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        var form = new HabitanteForm(FormGivenNames, FormPaternalSurname, FormMaternalSurname, FormPhone);
        var result = Selected is null
            ? await Padron.CreateHabitanteAsync(Session, FormFamilia.Id, form)
            : await Padron.UpdateHabitanteAsync(Session, Selected.Habitante.Id, FormFamilia.Id, form);

        await AfterChangeAsync(result, Selected is null ? "Integrante registrado." : "Cambios guardados.");
    }

    protected override string DeactivatedText() => "Habitante dado de baja.";

    protected override string ActivatedText() => "Habitante reactivado.";
}
