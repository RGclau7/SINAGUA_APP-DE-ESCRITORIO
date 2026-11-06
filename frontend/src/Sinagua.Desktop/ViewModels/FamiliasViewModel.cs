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

/// <summary>Un bloque de titular en el alta: uno por cada familia que todavía cabe en la casa.</summary>
public partial class TitularBlockViewModel(int number) : ObservableObject
{
    [ObservableProperty]
    private string _givenNames = "";

    [ObservableProperty]
    private string _paternalSurname = "";

    [ObservableProperty]
    private string _maternalSurname = "";

    [ObservableProperty]
    private string _phone = "";

    public int Number { get; } = number;

    /// <summary>El primero es obligatorio; los demás se llenan solo si ya viven ahí.</summary>
    public string Title => Number == 1 ? "Titular (quien paga el agua)" : $"Titular {Number} (opcional)";

    public bool IsRequired => Number == 1;

    public string NameLabel => IsRequired ? "Nombre(s) *" : "Nombre(s)";

    public string PaternalLabel => IsRequired ? "Apellido paterno *" : "Apellido paterno";

    public bool IsBlank => string.IsNullOrWhiteSpace(GivenNames) && string.IsNullOrWhiteSpace(PaternalSurname)
        && string.IsNullOrWhiteSpace(MaternalSurname) && string.IsNullOrWhiteSpace(Phone);

    public HabitanteForm ToForm() => new(GivenNames, PaternalSurname, MaternalSurname, Phone);
}

/// <summary>
/// Familias (CDU3 y CDU5). El "+" registra una casa según su paquete: primero el paquete y luego
/// tantos titulares como familias quepan (el primero obligatorio). La cuota la pone el paquete.
/// Clic en una fila: editar nombre, domicilio y titular, agregar integrantes o darla de baja.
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

    /// <summary>Paquete de la casa: cuántas familias caben y la cuota. Se elige primero.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaqueteInfo), nameof(HasPaquete))]
    private PaqueteOption? _formPaquete;

    /// <summary>La casa ya registrada que se eligió: su paquete y quién vive ahí.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaqueteInfo))]
    private CasaInfo? _casa;

    [ObservableProperty]
    private string _formFamilyName = "";

    /// <summary>
    /// Cuota especial de antes de los paquetes. Ya no se pide: solo se muestra (para poder quitarla)
    /// en las familias que todavía la tienen guardada.
    /// </summary>
    [ObservableProperty]
    private string _formCuotaEspecial = "";

    [ObservableProperty]
    private bool _showCuotaEspecial;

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

    /// <summary>Un bloque por cada familia que cabe todavía en la casa con el paquete elegido.</summary>
    public ObservableCollection<TitularBlockViewModel> Titulares { get; } = [];

    public bool HasPaquete => FormPaquete is not null;

    /// <summary>Lugares libres en la casa con el paquete elegido.</summary>
    public int Lugares => FormPaquete is null ? 0 : Math.Max(0, FormPaquete.Familias - (UsesExistingVivienda ? Casa?.Titulares.Count ?? 0 : 0));

    public bool IsFull => FormPaquete is not null && Lugares == 0;

    /// <summary>
    /// Solo para una casa ya registrada (el paquete ya dice su cuota y cuántas familias caben):
    /// "Ya vive: López. Queda 1 lugar."
    /// </summary>
    public string? PaqueteInfo => FormPaquete is null || !UsesExistingVivienda || Casa is not { Titulares.Count: > 0 } casa
        ? null
        : $"Ya vive: {string.Join(", ", casa.Titulares)}." + Lugares switch
        {
            0 => " Ya no cabe otra familia: elija un paquete con más familias.",
            1 => " Queda 1 lugar.",
            var n => $" Quedan {n} lugares.",
        };

    public bool HasPaqueteInfo => PaqueteInfo is not null;


    public bool UsesExistingVivienda
    {
        get => !UsesNewAddress;
        set => UsesNewAddress = !value;
    }

    public bool IsNew => Selected is null;

    public bool HasSharedWarning => SharedWarning is not null;

    public string FormTitle => Selected is null ? "Registrar titular" : $"Titular {Selected.Titular}";

    public string FormSubtitle => Selected is null
        ? "Elija el paquete y escriba quién paga el agua."
        : Selected.ViviendaLabel;

    public override string DeactivationHint => "También se darán de baja sus integrantes. No se borra nada: se conserva el historial y puede reactivarse.";

    protected override string EntityName => LocalFamilia.Entity;

    protected override PadronRecord? SelectedRecord => Selected?.Familia;

    protected override RowState? SelectedState => Selected?.State;

    partial void OnFormAddressChanged(string value) => _ = CheckSharedAddressAsync();

    partial void OnFormNeighborhoodChanged(string value) => _ = CheckSharedAddressAsync();

    partial void OnFormViviendaChanged(PadronOption? value)
    {
        if (Selected is null)
        {
            _ = LoadCasaAsync();
        }
    }

    partial void OnUsesNewAddressChanged(bool value)
    {
        if (Selected is null)
        {
            _ = CheckSharedAddressAsync();
            _ = LoadCasaAsync();
        }
    }

    partial void OnFormPaqueteChanged(PaqueteOption? value) => SyncTitulares();

    partial void OnCasaChanged(CasaInfo? value) => SyncTitulares();

    /// <summary>
    /// Casa nueva: se elige un paquete. Casa registrada: viene el suyo (se puede cambiar por uno
    /// con más familias) y se avisa quién vive ahí.
    /// </summary>
    private async Task LoadCasaAsync()
    {
        Casa = UsesExistingVivienda && FormVivienda is { } v ? await Padron.CasaInfoAsync(v.Id) : null;
        var list = await Padron.ActivePaquetesAsync(Casa?.PaqueteId);
        Paquetes.Clear();
        foreach (var p in list)
        {
            Paquetes.Add(p);
        }
        FormPaquete = Casa?.PaqueteId is { } id ? Paquetes.FirstOrDefault(p => p.Id == id) : null;
        OnPropertyChanged(nameof(PaqueteInfo));
    }

    /// <summary>Deja tantos bloques de titular como lugares queden (al menos uno), sin perder lo escrito.</summary>
    private void SyncTitulares()
    {
        OnPropertyChanged(nameof(Lugares));
        OnPropertyChanged(nameof(IsFull));
        OnPropertyChanged(nameof(PaqueteInfo));
        OnPropertyChanged(nameof(HasPaqueteInfo));
        var wanted = Math.Max(1, Lugares);
        while (Titulares.Count < wanted)
        {
            Titulares.Add(new TitularBlockViewModel(Titulares.Count + 1));
        }
        while (Titulares.Count > wanted && Titulares[^1].IsBlank)
        {
            Titulares.RemoveAt(Titulares.Count - 1);
        }
    }

    /// <summary>Solo para un domicilio escrito a mano que ya existe: en una casa elegida de la lista ya se ve quién vive.</summary>
    private async Task CheckSharedAddressAsync()
    {
        if (Selected is not null)
        {
            return;
        }

        SharedWarning = UsesNewAddress ? await Padron.SharedAddressWarningAsync(null, FormAddress, FormNeighborhood) : null;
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
        ShowCuotaEspecial = row.Familia.CuotaEspecialCents is not null;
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
        FormCuotaEspecial = "";
        ShowCuotaEspecial = false;
        FormHead = null;
        SharedWarning = null;
        ConfirmShared = false;
        Members.Clear();
        Titulares.Clear();
        _ = LoadCasaAsync();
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
            if (FormPaquete is null)
            {
                Message = "Elija el paquete de la casa.";
                return;
            }

            if (UsesExistingVivienda && FormVivienda is null)
            {
                Message = "Elija la casa.";
                return;
            }

            var otros = Titulares.Skip(1).Where(t => !t.IsBlank).Select(t => t.ToForm()).ToList();
            var form = new FamilyRegistration(
                UsesNewAddress ? null : FormVivienda!.Id,
                FormAddress, FormNeighborhood, FormReference, null,
                Titulares.FirstOrDefault()?.ToForm() ?? new HabitanteForm("", "", null, null),
                // Una casa elegida de la lista ya muestra quién vive ahí: no se vuelve a preguntar.
                ConfirmShared || UsesExistingVivienda, null, FormPaquete.Id, otros);
            var result = await Padron.RegisterFamilyAsync(Session, form);
            if (result.Confirmation == ConfirmationKind.SharedAddress)
            {
                SharedWarning = result.ConfirmationMessage;
                Message = "Marque la casilla para confirmar que es otro titular en la misma casa.";
                return;
            }

            await AfterChangeAsync(result, otros.Count > 0 ? $"Se registraron {otros.Count + 1} titulares." : "Titular registrado.");
            return;
        }

        if (FormVivienda is null)
        {
            Message = "Elija la vivienda de la familia.";
            return;
        }

        var updated = await Padron.UpdateFamiliaAsync(Session, Selected.Familia.Id, FormFamilyName, FormVivienda.Id, FormHead?.Id, ShowCuotaEspecial ? FormCuotaEspecial : null);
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
