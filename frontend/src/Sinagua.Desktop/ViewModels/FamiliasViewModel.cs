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

    public string Initials => Initial.Of(Name);

    public string CuotaLabel => Familia.CuotaEspecialCents is { } c ? $"Cuota especial {PadronDirectory.Money(c)}" : "Cuota de su paquete";

    public bool HasCuotaEspecial => Familia.CuotaEspecialCents is not null;

    public string HeadLabel => row.HeadName is { } head ? $"Titular: {head}" : "Sin titular";

    public bool HasNoHead => row.HeadName is null && Familia.IsActive;

    public string ViviendaLabel => row.ViviendaLabel;

    /// <summary>"Titular: José López".</summary>
    public string Detail => HeadLabel;

    /// <summary>"Paquete 2 · $350.00 al mes" (el de su casa).</summary>
    public string PaqueteLabel => row.PaqueteLabel ?? "Sin paquete";

    public bool HasNoPaquete => row.PaqueteLabel is null && Familia.IsActive;

    /// <summary>Familias de antes, sin correo: todavía no pueden recibir su PIN para la app.</summary>
    public bool HasNoEmail => string.IsNullOrWhiteSpace(Familia.Email) && Familia.IsActive;

    /// <summary>Cómo va con sus pagos (solo las familias activas).</summary>
    public EstadoPago Pago { get; } = row.Pago ?? EstadoPago.AlDia;

    public string PagoLabel => Pago.Label;

    public string PagoTip => Pago.Tip;

    public bool IsAlDia => Familia.IsActive && Pago.Kind == EstadoPagoKind.AlDia;

    public bool IsPorPagar => Familia.IsActive && Pago.Kind == EstadoPagoKind.PorPagar;

    public bool IsAtrasada => Familia.IsActive && Pago.Kind == EstadoPagoKind.Atrasada;
}

/// <summary>El titular de la familia que se registra: quien paga el agua.</summary>
public partial class TitularBlockViewModel : ObservableObject
{
    [ObservableProperty]
    private string _givenNames = "";

    [ObservableProperty]
    private string _paternalSurname = "";

    [ObservableProperty]
    private string _maternalSurname = "";

    [ObservableProperty]
    private string _phone = "";

    /// <summary>Correo de la familia: ahí le llega su PIN para entrar en la app móvil.</summary>
    [ObservableProperty]
    private string _email = "";

    public HabitanteForm ToForm() => new(GivenNames, PaternalSurname, MaternalSurname, Phone, Email);

    /// <summary>"Titular 2", "Titular 3"… (para los que se agregan a la misma casa).</summary>
    [ObservableProperty]
    private string _title = "";

    private readonly string _key = Guid.NewGuid().ToString("N")[..8];

    public string GivenField => $"titular-nombre-{_key}";

    public string PaternalField => $"titular-paterno-{_key}";

    public string EmailField => $"titular-correo-{_key}";
}

/// <summary>
/// Familias (CDU3 y CDU5). Cada fila es una familia con su titular y el paquete de su casa. El "+"
/// registra una familia: su titular, el paquete y la casa (nueva o ya registrada). La cuota la pone el paquete.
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

    /// <summary>El titular de la familia nueva.</summary>
    [ObservableProperty]
    private TitularBlockViewModel _titular = new();

    public bool HasPaquete => FormPaquete is not null;

    /// <summary>Otros titulares (otras familias) que se registran en la misma casa, hasta lo que permite el paquete.</summary>
    public ObservableCollection<TitularBlockViewModel> OtrosTitulares { get; } = [];

    private int YaViven => UsesExistingVivienda ? Casa?.Titulares.Count ?? 0 : 0;

    /// <summary>"2 de 3 familias en la casa".</summary>
    public string? Cupo => FormPaquete is null ? null
        : $"{YaViven + 1 + OtrosTitulares.Count} de {FormPaquete.Familias} {(FormPaquete.Familias == 1 ? "familia" : "familias")}";

    public bool CabeOtro => FormPaquete is not null && YaViven + 1 + OtrosTitulares.Count < FormPaquete.Familias;

    public string AgregarTitularText => CabeOtro ? "Agregar otro titular (otra familia en la misma casa)" : "Agregar otro titular";

    [RelayCommand]
    private void AddTitular()
    {
        if (FormPaquete is null)
        {
            FormAlertViewModel.Current.ShowMissing([new FormIssue("Primero elija el paquete de la casa: él dice cuántas familias caben.", "FormPaquete")]);
            return;
        }
        if (!CabeOtro)
        {
            WarnFull(() => AddTitular());
            return;
        }

        OtrosTitulares.Add(new TitularBlockViewModel());
        RenumberTitulares();
    }

    [RelayCommand]
    private void RemoveTitular(TitularBlockViewModel block)
    {
        OtrosTitulares.Remove(block);
        RenumberTitulares();
    }

    private void RenumberTitulares()
    {
        for (var i = 0; i < OtrosTitulares.Count; i++)
        {
            OtrosTitulares[i].Title = $"Titular {YaViven + i + 2}";
        }
        SyncTitulares();
    }

    /// <summary>
    /// "Este paquete solo permite 2 familias. Para agregar otra, amplíe el paquete", con un botón
    /// para cambiar ahí mismo al paquete que alcanza (lo escrito no se pierde).
    /// </summary>
    private void WarnFull(Action? after)
    {
        var necesarias = YaViven + 1 + OtrosTitulares.Count + (after is null ? 0 : 1);
        var mayor = Paquetes.Where(p => p.Familias >= necesarias).OrderBy(p => p.Familias).FirstOrDefault();
        var familias = FormPaquete!.Familias == 1 ? "1 familia" : $"{FormPaquete.Familias} familias";
        var nombre = FormPaquete.Label.Split(" · ")[0];
        var issues = new System.Collections.Generic.List<FormIssue>
        {
            new($"El {nombre} solo permite {familias} en la casa" + (YaViven > 0 ? $" y ya viven {YaViven}." : "."), "FormPaquete"),
            new(mayor is null
                ? "No hay un paquete con más familias. Créelo en Cuotas y paquetes, o registre a esta familia en otra casa."
                : $"Para agregar otra familia, amplíe el paquete: el {mayor.Label.Split(" · ")[0]} permite {mayor.Familias} familias."),
        };
        FormAlertViewModel.Current.ShowWithAction("Ya no caben más familias", "En esta casa:", issues,
            mayor is null ? null : $"Cambiar al {mayor.Label.Split(" · ")[0]}",
            mayor is null ? null : () =>
            {
                FormPaquete = mayor;
                after?.Invoke();
            });
    }

    /// <summary>Lugares libres en la casa con el paquete elegido.</summary>
    public int Lugares => FormPaquete is null ? 0 : Math.Max(0, FormPaquete.Familias - (UsesExistingVivienda ? Casa?.Titulares.Count ?? 0 : 0));

    public bool IsFull => FormPaquete is not null && Lugares == 0;

    /// <summary>
    /// Solo para una casa ya registrada (el paquete ya dice su cuota y cuántas familias caben):
    /// "Ya vive: López. Queda 1 lugar."
    /// </summary>
    public string? PaqueteInfo => FormPaquete is null || !UsesExistingVivienda || Casa is not { Titulares.Count: > 0 } casa
        ? null
        : $"Aquí ya vive: {string.Join(", ", casa.Titulares)}." + Lugares switch
        {
            0 => " Ya no cabe otra familia: elija un paquete con más familias.",
            1 => " Cabe 1 familia más.",
            var n => $" Caben {n} familias más.",
        };

    public bool HasPaqueteInfo => PaqueteInfo is not null;


    public bool UsesExistingVivienda
    {
        get => !UsesNewAddress;
        set => UsesNewAddress = !value;
    }

    public bool IsNew => Selected is null;

    public bool HasSharedWarning => SharedWarning is not null;

    public string FormTitle => Selected is not null ? $"Familia {Selected.Name}" : IsAddingToHouse ? "Agregar familia" : "Registrar familia";

    public string FormSubtitle => Selected?.ViviendaLabel ?? "";

    /// <summary>Alta de otra familia en una casa ya conocida: solo se piden los datos del titular.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    private bool _isAddingToHouse;

    public string CasaLabel => Casa?.Label ?? "";

    /// <summary>"Cupo: 1 de 2 familias · Paquete 2".</summary>
    public string CasaCupo => FormPaquete is null ? "" : $"Cupo: {YaViven} de {FormPaquete.Familias} {(FormPaquete.Familias == 1 ? "familia" : "familias")} · {FormPaquete.Label.Split(" · ")[0]}";

    public override string DeactivationHint => "No se borra nada: se conserva el historial y puede reactivarse.";

    protected override string EntityName => LocalFamilia.Entity;

    protected override PadronRecord? SelectedRecord => Selected?.Familia;

    protected override RowState? SelectedState => Selected?.State;

    partial void OnFormAddressChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && Message == "Escriba la dirección de la casa.")
        {
            Message = null;
        }
        _ = CheckSharedAddressAsync();
    }

    partial void OnFormNeighborhoodChanged(string value) => _ = CheckSharedAddressAsync();

    partial void OnFormViviendaChanged(PadronOption? value)
    {
        if (Selected is null)
        {
            _casaLoad = LoadCasaAsync();
        }
    }

    partial void OnUsesNewAddressChanged(bool value)
    {
        if (Selected is null)
        {
            _ = CheckSharedAddressAsync();
            _casaLoad = LoadCasaAsync();
        }
    }

    partial void OnFormPaqueteChanged(PaqueteOption? value)
    {
        // Lo que decía que faltaba ya se corrigió: no se deja el recuadro rojo.
        if (value is not null && Message is not null)
        {
            Message = null;
        }
        SyncTitulares();
    }

    partial void OnCasaChanged(CasaInfo? value) => RenumberTitulares();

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

    private void SyncTitulares()
    {
        OnPropertyChanged(nameof(CasaLabel));
        OnPropertyChanged(nameof(CasaCupo));
        OnPropertyChanged(nameof(Cupo));
        OnPropertyChanged(nameof(CabeOtro));
        OnPropertyChanged(nameof(AgregarTitularText));
        OnPropertyChanged(nameof(Lugares));
        OnPropertyChanged(nameof(IsFull));
        OnPropertyChanged(nameof(PaqueteInfo));
        OnPropertyChanged(nameof(HasPaqueteInfo));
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
        // La cuota especial (de antes de los paquetes) solo la corrige el administrador.
        ShowCuotaEspecial = row.Familia.CuotaEspecialCents is not null && CanManage;
        FormVivienda = Viviendas.FirstOrDefault(v => v.Id == row.Familia.ViviendaId);

        Members.Clear();
        foreach (var member in await Padron.MembersAsync(row.Familia.Id))
        {
            Members.Add(member);
        }
        FormHead = Members.FirstOrDefault(m => m.Id == row.Familia.HeadId);
        SharedWarning = null;

        // El titular, para corregir sus datos aquí.
        _editHead = row.Familia.HeadId is { } hid ? await Padron.HabitanteAsync(hid) : null;
        EditTitular = new TitularBlockViewModel
        {
            GivenNames = _editHead?.GivenNames ?? "",
            PaternalSurname = _editHead?.PaternalSurname ?? "",
            MaternalSurname = _editHead?.MaternalSurname ?? "",
            Phone = _editHead?.Phone ?? "",
        };
        HasEditHead = _editHead is not null;
        _editOriginalEmail = row.Familia.Email;
        EditEmail = row.Familia.Email ?? "";
        PinStatus = PinStatusFor(row.Familia, row.State);
        CanResendPin = row.Familia.IsActive && !string.IsNullOrWhiteSpace(row.Familia.Email);
        CasaFamilias.Clear();
        foreach (var f in await Padron.CasaFamiliasAsync(row.Familia.ViviendaId))
        {
            CasaFamilias.Add(f);
        }

        // Cuántas familias (titulares) hay en la casa y cuántas permite su paquete.
        var casa = await Padron.CasaInfoAsync(row.Familia.ViviendaId);
        var paquete = casa?.PaqueteId is { } pid ? (await Padron.ActivePaquetesAsync(pid)).FirstOrDefault(p => p.Id == pid) : null;
        var viven = casa?.Titulares.Count ?? 1;
        EditCupo = paquete is null ? $"{viven} {(viven == 1 ? "familia" : "familias")} en la casa"
            : $"{viven} de {paquete.Familias} {(paquete.Familias == 1 ? "familia" : "familias")} en la casa · {paquete.Label.Split(" · ")[0]}";
        EditCabeOtra = paquete is null || viven < paquete.Familias;
    }

    private Sinagua.Core.Padron.LocalHabitante? _editHead;

    private string? _editOriginalEmail;

    /// <summary>Correo de la familia que se está viendo (si cambia, le llega un PIN nuevo).</summary>
    [ObservableProperty]
    private string _editEmail = "";

    /// <summary>"PIN enviado el 9 nov 2026" o lo que falta para enviarlo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPinStatus))]
    private string? _pinStatus;

    public bool HasPinStatus => PinStatus is not null;

    /// <summary>Solo a una familia activa que ya tiene correo guardado.</summary>
    [ObservableProperty]
    private bool _canResendPin;

    private static string PinStatusFor(LocalFamilia familia, RowState state) => familia switch
    {
        { Email: null or "" } => "Sin correo: escríbalo y guarde para enviarle su PIN de la app.",
        { PinSentAt: { } sent } => $"PIN enviado a {familia.Email} el {sent.ToLocalTime():d MMM yyyy}.",
        _ when state == RowState.Pending => $"El PIN se enviará a {familia.Email} al sincronizar.",
        _ => $"PIN pendiente de envío a {familia.Email}. Si no le llegó, use «Reenviar PIN».",
    };

    /// <summary>Un PIN nuevo al correo de la familia (sale al sincronizar; el anterior deja de servir).</summary>
    [RelayCommand]
    private async Task ResendPinAsync()
    {
        if (Selected is { } row)
        {
            await AfterChangeAsync(await Padron.ResendPinAsync(Session, row.Familia.Id), "Listo.");
        }
    }

    /// <summary>Datos del titular de la familia que se está viendo.</summary>
    [ObservableProperty]
    private TitularBlockViewModel _editTitular = new();

    [ObservableProperty]
    private bool _hasEditHead;

    /// <summary>Las familias de la casa (cada una con su titular).</summary>
    public ObservableCollection<string> CasaFamilias { get; } = [];

    /// <summary>"1 de 2 familias en la casa · Paquete 2" (al ver una familia).</summary>
    [ObservableProperty]
    private string _editCupo = "";

    [ObservableProperty]
    private bool _editCabeOtra = true;

    private Task _casaLoad = Task.CompletedTask;

    /// <summary>
    /// Otra familia (otro titular) en la casa de la familia que se está viendo. Si el paquete ya no
    /// alcanza, se avisa y se ofrece ampliarlo.
    /// </summary>
    [RelayCommand]
    private async Task AddFamilyHereAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        await NewAtViviendaAsync(row.Familia.ViviendaId);
        await _casaLoad;
        if (FormPaquete is not null && IsFull)
        {
            WarnFull(null);
        }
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
        SetPage(result, "familias", "registradas");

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
        IsAddingToHouse = true;
        OnPropertyChanged(nameof(FormTitle));
    }

    private void ClearForm()
    {
        IsAddingToHouse = false;
        OtrosTitulares.Clear();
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
        Titular = new TitularBlockViewModel();
        OtrosTitulares.Clear();
        _casaLoad = LoadCasaAsync();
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
            var check = FormCheck.New()
                .When(FormPaquete is null, "FormPaquete", "Elija el paquete de la casa.")
                .Text(Titular.GivenNames, "GivenNames", "Escriba el nombre o nombres del titular.")
                .Text(Titular.PaternalSurname, "PaternalSurname", "Escriba el apellido paterno del titular.")
                .Phone(Titular.Phone, "Phone", false, "", "El teléfono debe tener 10 dígitos (o déjelo vacío).")
                .Text(Titular.Email, "Email", "Escriba el correo de la familia: ahí le llega su PIN para la app.")
                .When(!string.IsNullOrWhiteSpace(Titular.Email) && PadronDirectory.ValidateEmail(Titular.Email) is not null, "Email", "Escriba un correo válido, por ejemplo familia@gmail.com.")
                .When(UsesExistingVivienda && FormVivienda is null, "FormVivienda", "Elija la casa de la lista.")
                .When(UsesNewAddress && string.IsNullOrWhiteSpace(FormAddress), "FormAddress", "Escriba la dirección de la casa.");
            foreach (var otro in OtrosTitulares)
            {
                check.Text(otro.GivenNames, otro.GivenField, $"{otro.Title}: escriba el nombre o nombres.")
                    .Text(otro.PaternalSurname, otro.PaternalField, $"{otro.Title}: escriba el apellido paterno.")
                    .Text(otro.Email, otro.EmailField, $"{otro.Title}: escriba el correo de su familia.")
                    .When(!string.IsNullOrWhiteSpace(otro.Email) && PadronDirectory.ValidateEmail(otro.Email) is not null, otro.EmailField, $"{otro.Title}: escriba un correo válido.");
            }
            if (check.Warn())
            {
                Message = check.First;
                return;
            }
            if (FormPaquete is not null && YaViven + 1 + OtrosTitulares.Count > FormPaquete.Familias)
            {
                Message = $"El paquete elegido no alcanza para {YaViven + 1 + OtrosTitulares.Count} familias.";
                WarnFull(null);
                return;
            }

            var form = new FamilyRegistration(
                UsesNewAddress ? null : FormVivienda!.Id,
                FormAddress, FormNeighborhood, FormReference, null,
                Titular.ToForm(),
                // Una casa elegida de la lista ya muestra quién vive ahí: no se vuelve a preguntar.
                ConfirmShared || UsesExistingVivienda, null, FormPaquete!.Id,
                [.. OtrosTitulares.Select(o => o.ToForm())]);
            var result = await Padron.RegisterFamilyAsync(Session, form);
            if (result.Confirmation == ConfirmationKind.SharedAddress)
            {
                SharedWarning = result.ConfirmationMessage;
                Message = "Marque la casilla para confirmar que es otra familia en la misma casa.";
                return;
            }

            var correos = OtrosTitulares.Count == 0 ? "Su PIN para la app llegará a su correo." : "Cada familia recibirá su PIN para la app en su correo.";
            await AfterChangeAsync(result, $"Familia registrada. {correos}");
            return;
        }

        var edit = FormCheck.New()
            .Text(FormFamilyName, "FormFamilyName", "Escriba el nombre de la familia.")
            .When(FormVivienda is null, "FormViviendaEdit", "Elija la vivienda de la familia.")
            .When(_editHead is not null && string.IsNullOrWhiteSpace(EditTitular.GivenNames), "EditGivenNames", "Escriba el nombre o nombres del titular.")
            .When(_editHead is not null && string.IsNullOrWhiteSpace(EditTitular.PaternalSurname), "EditPaternalSurname", "Escriba el apellido paterno del titular.")
            .Phone(EditTitular.Phone, "EditPhone", false, "", "El teléfono debe tener 10 dígitos (o déjelo vacío).")
            .When(!string.IsNullOrEmpty(_editOriginalEmail) && string.IsNullOrWhiteSpace(EditEmail), "EditEmail", "Escriba el correo de la familia: ahí le llega su PIN para la app.")
            .When(!string.IsNullOrWhiteSpace(EditEmail) && PadronDirectory.ValidateEmail(EditEmail) is not null, "EditEmail", "Escriba un correo válido, por ejemplo familia@gmail.com.");
        if (edit.Warn())
        {
            Message = edit.First;
            return;
        }

        // Los datos del titular se corrigen aquí mismo (ya no hay pestaña de integrantes).
        if (_editHead is { } head)
        {
            var form = EditTitular.ToForm();
            if (form.GivenNames.Trim() != head.GivenNames || form.PaternalSurname.Trim() != head.PaternalSurname
                || (form.MaternalSurname ?? "").Trim() != (head.MaternalSurname ?? "") || Sinagua.Core.Users.Registration.NormalizePhone(form.Phone ?? "") != (head.Phone ?? ""))
            {
                var titular = await Padron.UpdateHabitanteAsync(Session, head.Id, Selected.Familia.Id, form);
                if (!titular.Success)
                {
                    await AfterChangeAsync(titular, "");
                    return;
                }
            }
        }

        // Correo: si no cambió se deja igual; si cambió, el servidor envía un PIN nuevo al correo nuevo.
        var email = PadronDirectory.NormalizeEmail(EditEmail);
        var emailChanged = email != PadronDirectory.NormalizeEmail(_editOriginalEmail);
        var updated = await Padron.UpdateFamiliaAsync(Session, Selected.Familia.Id, FormFamilyName, FormVivienda.Id, Selected.Familia.HeadId,
            ShowCuotaEspecial ? FormCuotaEspecial : null, emailChanged ? EditEmail : null);
        await AfterChangeAsync(updated, emailChanged ? $"Cambios guardados: el PIN nuevo llegará a {email}." : "Cambios guardados.");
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

    protected override string DeactivatedText() => "Familia dada de baja.";

    protected override string ActivatedText() => "Familia reactivada.";
}
