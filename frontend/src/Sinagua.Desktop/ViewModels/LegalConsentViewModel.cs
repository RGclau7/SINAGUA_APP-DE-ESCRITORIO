using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Antes de usar el sistema (la primera vez, o si cambió un texto): aceptar el aviso de privacidad y,
/// si es administrador, el acuerdo de uso y encargo de datos a nombre del comité.
/// </summary>
public partial class LegalConsentViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private readonly Action _onAccepted;
    private readonly Func<Task> _onExit;
    private readonly Guid? _communityId;

    public LegalConsentViewModel(ISinaguaApi api, UserSession session, Action onAccepted, Func<Task> onExit)
    {
        _api = api;
        _onAccepted = onAccepted;
        _onExit = onExit;
        _communityId = session.CommunityId;
        Name = session.Name;
        CommunityName = session.CommunityName;
        NeedsAviso = session.PendingLegal.Contains(LegalDocs.Aviso);
        NeedsAcuerdo = session.PendingLegal.Contains(LegalDocs.Acuerdo);
    }

    public string Name { get; }

    public string? CommunityName { get; }

    public bool NeedsAviso { get; }

    public bool NeedsAcuerdo { get; }

    public bool HasCommunity => _communityId is not null;

    public string AcuerdoText => $"Acepto, a nombre del Comité del Agua de {CommunityName ?? "mi comunidad"}, el acuerdo de uso y encargo de datos: el comité es responsable de la información de sus familias y SINAGUA solo la resguarda.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    private bool _acceptsAviso;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    private bool _acceptsAcuerdo;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    private bool CanAccept() => !IsBusy && (!NeedsAviso || AcceptsAviso) && (!NeedsAcuerdo || AcceptsAcuerdo);

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private async Task AcceptAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var docs = new List<string>();
            if (NeedsAviso) docs.Add(LegalDocs.Aviso);
            if (NeedsAcuerdo) docs.Add(LegalDocs.Acuerdo);
            var result = await _api.AcceptLegalAsync(new LegalAcceptRequest(docs));
            if (result.LegalPendiente.Count > 0)
            {
                ErrorMessage = "No se pudo guardar tu aceptación. Intenta de nuevo.";
                return;
            }

            _onAccepted();
        }
        catch (Exception)
        {
            ErrorMessage = "No se pudo guardar tu aceptación. Revisa tu conexión a internet e intenta de nuevo.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ExitAsync() => _onExit();

    [RelayCommand]
    private void OpenAviso() => LegalLinks.Open(_communityId is { } id ? LegalLinks.Comunidad(id) : LegalLinks.Plataforma);

    [RelayCommand]
    private void OpenPlataforma() => LegalLinks.Open(LegalLinks.Plataforma);

    [RelayCommand]
    private void OpenAcuerdo() => LegalLinks.Open(LegalLinks.Acuerdo);
}
