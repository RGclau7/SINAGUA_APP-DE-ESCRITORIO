using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Padron;

namespace Sinagua.Desktop.ViewModels;

public class FamiliaRowViewModel(FamiliaRow row) : PadronRowViewModel(row.Familia, row.State, row.Message)
{
    public LocalFamilia Familia { get; } = row.Familia;

    public string Name => Familia.Name;

    /// <summary>Quien paga el agua (como aparece en la hoja de cobro).</summary>
    public string Titular => row.HeadName ?? Familia.Name;

    public string Initials => Initial.Of(Titular);

    public string CuotaLabel => Familia.CuotaEspecialCents is { } c ? $"Cuota especial {PadronDirectory.Money(c)}" : "Cuota de su paquete";

    public bool HasCuotaEspecial => Familia.CuotaEspecialCents is not null;

    public string HeadLabel => row.HeadName is { } head ? $"Titular: {head}" : "Sin titular";

    public bool HasNoHead => row.HeadName is null && Familia.IsActive;

    public string ViviendaLabel => row.ViviendaLabel;

    public string MembersLabel => row.Members == 1 ? "1 integrante" : $"{row.Members} integrantes";
}

/// <summary>
/// Familias (CDU3 y CDU5). El "+" registra en un paso la familia, su titular y su domicilio; si el
/// domicilio ya tiene familias avisa y pide confirmar. Clic en una fila: editar nombre, domicilio y
/// titular, agregar integrantes o darla de baja.
/// </summary>
public partial class FamiliasViewModel : PadronListViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(IsNew))]
    private FamiliaRowViewModel? _selected;

    // Alta: domicilio nuevo o una vivienda ya registrada.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesExistingVivienda))]
    private bool _usesNewAddress = true;

    [ObservableProperty]
    private string _formAddress = "";

    [ObservableProperty]
    private string _formNeighborhood = "";

    [ObservableProperty]
    private string _formReference = "";

    [ObservableProperty]
    private PadronOption? _formVivienda;

    /// <summary>Paquete de la casa: cuántas familias caben y la cuota (null = el que ya tenga).</summary>
    [ObservableProperty]
    private PaqueteOption? _formPaquete;

    [ObservableProperty]
    private string _formFamilyName = "";

    [ObservableProperty]
    private string _formGivenNames = "";

    [ObservableProperty]
    private string _formPaternalSurname = "";

    [ObservableProperty]
    private string _formMaternalSurname = "";

    [ObservableProperty]
    private string _formPhone = "";

    /// <summary>Cuota mensual de este titular si paga más que la normal (vacío = normal).</summary>
    [ObservableProperty]
    private string _formCuotaEspecial = "";

    /// <summary>"En … ya vive: …": el domicilio ya tiene familias.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSharedWarning))]
    private string? _sharedWarning;

    [ObservableProperty]
    private bool _confirmShared;

    // Edición
    [ObservableProperty]
    private PadronOption? _formHead;

    public FamiliasViewModel(PadronViewModel owner, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, padron, session, connection)
    {
    }

    public ObservableCollection<FamiliaRowViewModel> Rows { get; } = [];

    public ObservableCollection<PadronOption> Viviendas { get; } = [];

    public ObservableCollection<PaqueteOption> Paquetes { get; } = [];

    public ObservableCollection<PadronOption> Members { get; } = [];

    public bool UsesExistingVivienda
    {
        get => !UsesNewAddress;
        set => UsesNewAddress = !value;
    }

    public bool IsNew => Selected is null;

    public bool HasSharedWarning => SharedWarning is not null;

    public string FormTitle => Selected is null ? "Registrar titular" : $"Titular {Selected.Titular}";

    public string FormSubtitle => Selected is null
        ? "Registre a quien paga el agua y su casa. Una casa puede tener varios titulares. Los campos con * son obligatorios."
        : Selected.ViviendaLabel;

    /// <summary>Sugerencia del nombre: los apellidos del titular.</summary>
    public string FamilyNameHint => SuggestedName().Length > 0 ? $"Si lo deja vacío: {SuggestedName()}" : "Ej. López Ruiz";

    public override string DeactivationHint => "También se darán de baja sus integrantes. No se borra nada: se conserva el historial y puede reactivarse.";

    protected override string EntityName => LocalFamilia.Entity;

    protected override PadronRecord? SelectedRecord => Selected?.Familia;

    protected override RowState? SelectedState => Selected?.State;

    private string SuggestedName() => Sinagua.Core.Users.Registration.Clean($"{FormPaternalSurname} {FormMaternalSurname}");

    partial void OnFormPaternalSurnameChanged(string value) => OnPropertyChanged(nameof(FamilyNameHint));

    partial void OnFormMaternalSurnameChanged(string value) => OnPropertyChanged(nameof(FamilyNameHint));

    partial void OnFormAddressChanged(string value) => _ = CheckSharedAddressAsync();

    partial void OnFormNeighborhoodChanged(string value) => _ = CheckSharedAddressAsync();

    partial void OnFormViviendaChanged(PadronOption? value) => _ = CheckSharedAddressAsync();

    partial void OnUsesNewAddressChanged(bool value)
    {
        _ = CheckSharedAddressAsync();
        _ = LoadPaquetesAsync();
    }

    /// <summary>Casa nueva: se elige un paquete (viene el más chico). Casa registrada: se deja el suyo o se cambia.</summary>
    private async Task LoadPaquetesAsync()
    {
        var list = await Padron.ActivePaquetesAsync();
        Paquetes.Clear();
        if (!UsesNewAddress)
        {
            Paquetes.Add(PaqueteOption.Keep);
        }
        foreach (var p in list)
        {
            Paquetes.Add(p);
        }
        // Casa nueva: hay que escoger un paquete. Casa registrada: por omisión se queda con el suyo.
        FormPaquete = UsesNewAddress ? null : Paquetes.FirstOrDefault();
    }

    private async Task CheckSharedAddressAsync()
    {
        if (Selected is not null)
        {
            return;
        }

        SharedWarning = UsesNewAddress
            ? await Padron.SharedAddressWarningAsync(null, FormAddress, FormNeighborhood)
            : FormVivienda is { } v ? await Padron.SharedAddressWarningAsync(v.Id, "", null) : null;
        ConfirmShared = false;
    }

    partial void OnSelectedChanged(FamiliaRowViewModel? value)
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
        _ = LoadEditAsync(value);
    }

    private async Task LoadEditAsync(FamiliaRowViewModel row)
    {
        await LoadViviendasAsync(includeId: row.Familia.ViviendaId, label: row.ViviendaLabel);
        FormFamilyName = row.Familia.Name;
        FormCuotaEspecial = row.Familia.CuotaEspecialCents is { } c ? (c / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
        FormVivienda = Viviendas.FirstOrDefault(v => v.Id == row.Familia.ViviendaId);

        Members.Clear();
        foreach (var member in await Padron.MembersAsync(row.Familia.Id))
        {
            Members.Add(member);
        }
        FormHead = Members.FirstOrDefault(m => m.Id == row.Familia.HeadId);
        SharedWarning = null;
    }

    /// <summary>Viviendas activas para elegir (más la actual, aunque esté de baja).</summary>
    private async Task LoadViviendasAsync(Guid? includeId = null, string? label = null)
    {
        Viviendas.Clear();
        foreach (var vivienda in await Padron.ActiveViviendasAsync())
        {
            Viviendas.Add(vivienda);
        }
        if (includeId is { } id && Viviendas.All(v => v.Id != id))
        {
            Viviendas.Insert(0, new PadronOption(id, $"{label} (de baja)"));
        }
    }

    public override async Task RefreshAsync()
    {
        var selectedId = Selected?.Familia.Id;
        var result = await Padron.ListFamiliasAsync(Session, Search, StatusFilter.Value, Page);

        Refreshing = true;
        Rows.Clear();
        foreach (var row in result.Rows)
        {
            Rows.Add(new FamiliaRowViewModel(row));
        }
        SetPage(result, "titulares", "registrados");

        if (selectedId is not null && IsFormOpen && Rows.FirstOrDefault(r => r.Familia.Id == selectedId) is { } again)
        {
            Selected = again;
        }
        Refreshing = false;
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        Selected = null;
        ClearForm();
        await LoadViviendasAsync();
        OpenForm();
    }

    /// <summary>Alta de otra familia en una vivienda ya registrada (desde la pestaña Viviendas).</summary>
    public async Task NewAtViviendaAsync(Guid viviendaId)
    {
        await NewAsync();
        UsesNewAddress = false;
        FormVivienda = Viviendas.FirstOrDefault(v => v.Id == viviendaId);
    }

    private void ClearForm()
    {
        UsesNewAddress = true;
        FormAddress = "";
        FormNeighborhood = "";
        FormReference = "";
        FormVivienda = null;
        FormFamilyName = "";
        FormGivenNames = "";
        FormPaternalSurname = "";
        FormMaternalSurname = "";
        FormPhone = "";
        FormCuotaEspecial = "";
        FormHead = null;
        SharedWarning = null;
        ConfirmShared = false;
        Members.Clear();
        _ = LoadPaquetesAsync();
    }

    protected override void CloseForm()
    {
        base.CloseForm();
        Selected = null;
    }

    protected override async Task SaveCoreAsync()
    {
        if (Selected is null)
        {
            if (UsesExistingVivienda && FormVivienda is null)
            {
                Message = "Elija la vivienda de la familia.";
                return;
            }

            if (FormPaquete is null)
            {
                Message = "Elija el paquete de la casa.";
                return;
            }

            var form = new FamilyRegistration(
                UsesNewAddress ? null : FormVivienda!.Id,
                FormAddress, FormNeighborhood, FormReference, FormFamilyName,
                new HabitanteForm(FormGivenNames, FormPaternalSurname, FormMaternalSurname, FormPhone),
                ConfirmShared, FormCuotaEspecial, FormPaquete?.Id);
            var result = await Padron.RegisterFamilyAsync(Session, form);
            if (result.Confirmation == ConfirmationKind.SharedAddress)
            {
                SharedWarning = result.ConfirmationMessage;
                Message = "Marque la casilla para confirmar que es otro titular en la misma casa.";
                return;
            }

            await AfterChangeAsync(result, "Titular registrado.");
            return;
        }

        if (FormVivienda is null)
        {
            Message = "Elija la vivienda de la familia.";
            return;
        }

        var updated = await Padron.UpdateFamiliaAsync(Session, Selected.Familia.Id, FormFamilyName, FormVivienda.Id, FormHead?.Id, FormCuotaEspecial);
        await AfterChangeAsync(updated, "Cambios guardados.");
    }

    [RelayCommand]
    private async Task AddMemberAsync()
    {
        if (Selected is { } row)
        {
            var familiaId = row.Familia.Id;
            CloseForm();
            await Owner.AddMemberAsync(familiaId);
        }
    }

    protected override string DeactivatedText() => "Titular dado de baja.";

    protected override string ActivatedText() => "Titular reactivado.";
}
