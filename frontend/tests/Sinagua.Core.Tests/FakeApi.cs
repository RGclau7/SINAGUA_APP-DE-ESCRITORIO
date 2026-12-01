using Sinagua.Core.Api;

namespace Sinagua.Core.Tests;

public class FakeApi : ISinaguaApi
{
    public bool HasSession { get; set; } = true;

    public bool Offline { get; set; }

    public List<PushRequest> Pushes { get; } = [];

    public List<RegisterDeviceRequest> Registrations { get; } = [];

    public Func<PushMutation, PushResult>? Decide { get; set; }

    public Guid CommunityId { get; set; } = Guid.NewGuid();

    /// <summary>Simula que el usuario en sesión es de otra comunidad que el equipo.</summary>
    public bool OtherCommunity { get; set; }

    public List<ServerChange> ServerChanges { get; } = [];

    /// <summary>Lo que /sync/pull devuelve como scope (entidades ocultas al usuario).</summary>
    public string Scope { get; set; } = "all";

    /// <summary>Entidades que el servidor no envía con el scope actual.</summary>
    public HashSet<string> HiddenEntities { get; } = [];

    /// <summary>Usuarios que acepta el login falso: correo → (contraseña, usuario).</summary>
    public Dictionary<string, (string Password, UserInfo User)> Users { get; } = [];

    /// <summary>Código de error que devolverá el próximo login (ej. account_inactive).</summary>
    public string? LoginError { get; set; }

    public int Logins { get; private set; }

    public int Logouts { get; private set; }

    public string? CurrentToken { get; private set; }

    /// <summary>Documentos legales que aceptó la cuenta en sesión (POST legal/aceptar).</summary>
    public List<string> LegalAccepted { get; } = [];

    public Task<LegalAcceptResponse> AcceptLegalAsync(LegalAcceptRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        LegalAccepted.AddRange(request.Documentos);
        return Task.FromResult(new LegalAcceptResponse([]));
    }

    /// <summary>Cómo aparece la comunidad en la página web (GET/PATCH /ajustes y su foto).</summary>
    public PaginaWebInfo PaginaWeb { get; set; } = new("San Isidro", false, null, null, false, null);

    public string? FotoSubida { get; private set; }

    public Task<PaginaWebInfo> GetPaginaWebAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(PaginaWeb);
    }

    public Task<PaginaWebInfo> UpdatePaginaWebAsync(PaginaWebUpdate request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        PaginaWeb = PaginaWeb with
        {
            PublicarWeb = request.PublicarWeb, Lat = request.Lat, Lng = request.Lng,
            PaginaWeb = request.PublicarWeb ? "https://sinagua.pages.dev/comunidad/san-isidro" : null,
        };
        return Task.FromResult(PaginaWeb);
    }

    public Task<PaginaWebInfo> UploadFotoComunidadAsync(string filePath, CancellationToken ct = default)
    {
        ThrowIfOffline();
        FotoSubida = filePath;
        PaginaWeb = PaginaWeb with { TieneFoto = true };
        return Task.FromResult(PaginaWeb);
    }

    /// <summary>Perfil que devuelve GET perfil (si es null, se arma con el usuario que entró).</summary>
    public PerfilInfo? Perfil { get; set; }

    /// <summary>Foto de perfil guardada (null: el servidor responde 404).</summary>
    public byte[]? FotoPerfil { get; set; }

    public Task<PerfilInfo> GetPerfilAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(Perfil ?? new PerfilInfo("Usuario de prueba", null, null, null, "prueba@sinagua.mx", null, null, "administrador", "San Isidro", null, null, FotoPerfil is not null));
    }

    public Task<byte[]> DownloadFotoPerfilAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return FotoPerfil is null
            ? throw new ApiException(System.Net.HttpStatusCode.NotFound, "not_found", "Esta cuenta no tiene foto.")
            : Task.FromResult(FotoPerfil);
    }

    /// <summary>Bytes de la foto que "tiene" el servidor; si es null y hay foto subida, se lee ese archivo.</summary>
    public byte[]? FotoGuardada { get; set; }

    public Task<byte[]> DownloadFotoComunidadAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        var bytes = FotoGuardada ?? (FotoSubida is { } f ? File.ReadAllBytes(f) : null);
        return bytes is null
            ? throw new ApiException(System.Net.HttpStatusCode.NotFound, "not_found", "Esta comunidad no tiene foto.")
            : Task.FromResult(bytes);
    }

    public Task<PaginaWebInfo> DeleteFotoComunidadAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        FotoSubida = null;
        PaginaWeb = PaginaWeb with { TieneFoto = false };
        return Task.FromResult(PaginaWeb);
    }

    public UserInfo AddUser(string email, string password, string panel = "administrador", Guid? communityId = null)
    {
        var user = new UserInfo(Guid.NewGuid(), "Usuario " + email, email, [panel], panel,
            panel == "superadministrador" ? null : new CommunityInfo(communityId ?? CommunityId, "San Isidro"));
        Users[email] = (password, user);
        return user;
    }

    public Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        Logins++;
        if (LoginError is not null)
        {
            throw new ApiException(System.Net.HttpStatusCode.Forbidden, LoginError, "Rechazado: " + LoginError);
        }
        if (!Users.TryGetValue(request.Email, out var entry) || entry.Password != request.Password)
        {
            throw new ApiException(System.Net.HttpStatusCode.Unauthorized, "invalid_credentials", "Correo o contraseña incorrectos.");
        }
        // Verificación en dos pasos: equipos de confianza por correo.
        if (TwoFactorCode is not null && !TrustedDevices.Contains((request.Email, request.DeviceId)))
        {
            if (request.TwoFactorCode is null)
            {
                CodesSent++;
                throw new ApiException(System.Net.HttpStatusCode.Forbidden, "two_factor_required",
                    "Es la primera vez que entras en este equipo. Te enviamos un código de 6 números a us•••@sanisidro.mx.");
            }
            if (request.TwoFactorCode != TwoFactorCode)
            {
                throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "pin_invalid", "El PIN no es correcto. Le quedan 4 intentos.");
            }
            TrustedDevices.Add((request.Email, request.DeviceId));
        }

        CurrentToken = "token-" + Guid.NewGuid();
        return Task.FromResult(new LoginResponse(CurrentToken, "Bearer", DateTimeOffset.UtcNow.AddHours(12), 30, entry.User));
    }

    /// <summary>Si se define, el login pide este código en equipos que no son de confianza.</summary>
    public string? TwoFactorCode { get; set; }

    public int CodesSent { get; private set; }

    public HashSet<(string Email, Guid? Device)> TrustedDevices { get; } = [];

    public List<(Guid Community, InviteRequest Request)> Invitations { get; } = [];

    public List<ActivateAccountRequest> Activations { get; } = [];

    /// <summary>PIN de activación aceptado (correo → PIN).</summary>
    public Dictionary<string, string> ActivationPins { get; } = [];

    public Task<InviteResponse> InviteAsync(Guid communityId, InviteRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        Invitations.Add((communityId, request));
        return Task.FromResult(new InviteResponse(Guid.NewGuid(), request.Name, request.Email, request.Role, "pending", 48));
    }

    public Task<ActivateAccountResponse> ActivateAccountAsync(ActivateAccountRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (!ActivationPins.TryGetValue(request.Email, out var pin) || pin != request.Pin)
        {
            throw new ApiException(System.Net.HttpStatusCode.Gone, "pin_expired", "Ese PIN ya venció. Pida uno nuevo al superadministrador.");
        }
        Activations.Add(request);
        ActivationPins.Remove(request.Email);
        AddUser(request.Email, request.Password, "cobrador");
        return Task.FromResult(new ActivateAccountResponse(true, request.Email, "Usuario " + request.Email));
    }

    // Autorizaciones de salidas del cobrador (Fase 3).
    public string? AutorizacionCodigo { get; set; }

    public long AutorizacionMax { get; set; } = 100_000;

    public List<RedeemAutorizacionRequest> Redeemed { get; } = [];

    public List<CreateAutorizacionRequest> AutorizacionesCreadas { get; } = [];

    public Task<AutorizacionInfo> RedeemAutorizacionAsync(RedeemAutorizacionRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (request.Codigo != AutorizacionCodigo)
        {
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "autorizacion_invalida", "El código de autorización no es correcto o ya se usó.");
        }
        AutorizacionCodigo = null;
        Redeemed.Add(request);
        return Task.FromResult(new AutorizacionInfo(Guid.NewGuid(), Guid.NewGuid(), "Juan", AutorizacionMax, null, "usada",
            DateTimeOffset.UtcNow.AddMinutes(30), DateTimeOffset.UtcNow, "Lupita Admin", DateTimeOffset.UtcNow, request.AmountCents, request.GastoId));
    }

    public Task<AutorizacionesResponse> GetAutorizacionesAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(new AutorizacionesResponse(50_000, [new CobradorOption(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Juan Pérez Gómez")], Autorizaciones.ToList()));
    }

    public List<AutorizacionInfo> Autorizaciones { get; } = [];

    public Task<AutorizacionInfo> CreateAutorizacionAsync(CreateAutorizacionRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        AutorizacionesCreadas.Add(request);
        var a = new AutorizacionInfo(Guid.NewGuid(), request.CobradorId, "Juan Pérez Gómez", request.MaxAmountCents, request.Motivo, "vigente",
            DateTimeOffset.Now.AddMinutes(30), DateTimeOffset.Now, "Usuario admin", null, null, null, "482913");
        Autorizaciones.Insert(0, a with { Codigo = null });
        return Task.FromResult(a);
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        Logouts++;
        CurrentToken = null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Si se define, la próxima llamada de sincronización (registro, push o pull) falla con este
    /// código, como hace el middleware del servidor (ej. account_inactive, unauthenticated).
    /// </summary>
    public string? SyncError { get; set; }

    private void ThrowIfSyncError()
    {
        if (SyncError is not null)
        {
            var code = SyncError;
            SyncError = null;
            throw new ApiException(System.Net.HttpStatusCode.Forbidden, code, "Rechazado: " + code);
        }
    }

    public List<CommunitySummary> Communities { get; } = [];

    public List<CreateCommunityRequest> CreatedCommunities { get; } = [];

    public Task<IReadOnlyList<CommunitySummary>> ListCommunitiesAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult<IReadOnlyList<CommunitySummary>>(Communities.ToList());
    }

    public Task<CommunitySummary> CreateCommunityAsync(CreateCommunityRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (Communities.Any(c => c.Name == request.Name))
        {
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "validation_error", "Los datos enviados no son válidos.",
                new Dictionary<string, string[]> { ["name"] = ["Ya existe una comunidad con ese nombre."] });
        }

        CreatedCommunities.Add(request);
        var created = new CommunitySummary(Guid.NewGuid(), request.Name, request.State, request.Municipality, request.Locality,
            request.ContactPhone, request.ContactEmail, true);
        Communities.Add(created);
        return Task.FromResult(created);
    }

    // Superadministrador: PIN de seguridad, cambio de administrador, activar o desactivar.
    public string? SecurityPin { get; set; }

    public int PinFailures { get; private set; }

    public Dictionary<Guid, List<CommunityUser>> CommunityUsers { get; } = [];

    public List<(Guid Community, ChangeAdminRequest Request)> AdminChanges { get; } = [];

    public List<SuperAdminInfo> SuperAdmins { get; } = [];

    public List<SuperBitacoraEntry> SuperBitacora { get; } = [];

    public Task<IReadOnlyList<SuperBitacoraEntry>> GetSuperBitacoraAsync(int page, Guid? userId = null, CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult<IReadOnlyList<SuperBitacoraEntry>>(SuperBitacora
            .Where(e => userId is null || e.UserId == userId).OrderByDescending(e => e.Id).Skip((page - 1) * 30).Take(30).ToList());
    }

    public Task<IReadOnlyList<SuperAdminInfo>> GetSuperAdminsAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult<IReadOnlyList<SuperAdminInfo>>(SuperAdmins.OrderBy(s => s.Name).ToList());
    }

    public Task<SuperAdminInfo> InviteSuperAdminAsync(InviteSuperAdminRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (SecurityPin is null)
        {
            throw new ApiException(System.Net.HttpStatusCode.Conflict, "pin_not_set", "Primero cree su PIN de seguridad.");
        }
        if (request.Pin != SecurityPin)
        {
            PinFailures++;
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "pin_invalid", $"El PIN no es correcto. Le quedan {5 - PinFailures} intentos.");
        }
        if (SuperAdmins.Any(s => s.Email == request.Email))
        {
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "validation_error", "Ese correo ya está registrado.");
        }
        var nuevo = new SuperAdminInfo(Guid.NewGuid(), request.Name, request.Email, "pending", false, request.Phone, request.Permisos);
        SuperAdmins.Add(nuevo);
        return Task.FromResult(nuevo);
    }

    public Task<SuperAdminInfo> UpdateSuperAdminAsync(Guid id, UpdateSuperAdminRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (request.Pin != SecurityPin)
        {
            PinFailures++;
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "pin_invalid", $"El PIN no es correcto. Le quedan {5 - PinFailures} intentos.");
        }
        var i = SuperAdmins.FindIndex(s => s.Id == id);
        var updated = SuperAdmins[i] with { Name = request.Name, Email = request.Email, Phone = request.Phone, Permisos = request.Permisos };
        SuperAdmins[i] = updated;
        return Task.FromResult(updated);
    }

    public Task<SecurityPinStatus> GetSecurityPinStatusAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(new SecurityPinStatus(SecurityPin is not null));
    }

    public Task<SecurityPinStatus> SetSecurityPinAsync(SetSecurityPinRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        SecurityPin = request.Pin;
        return Task.FromResult(new SecurityPinStatus(true));
    }

    public Dictionary<Guid, CommunityDetail> CommunityDetails { get; } = [];

    public Task<CommunityDetail> GetCommunityAsync(Guid communityId, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (CommunityDetails.TryGetValue(communityId, out var detail))
        {
            return Task.FromResult(detail);
        }
        var c = Communities.Single(x => x.Id == communityId);
        return Task.FromResult(new CommunityDetail(c.Id, c.Name, c.State, c.Municipality, c.Locality, c.ContactPhone, c.ContactEmail,
            c.IsActive, c.Zone, null, null, c.UsersCount, c.Admin, new CommunityPeople(0, 0, 0, 0), 0));
    }

    public Dictionary<Guid, CommunityStats> CommunityStats { get; } = [];

    public List<CommunityComparison> Comparison { get; } = [];

    public List<int> StatsMonthsAsked { get; } = [];

    public Task<CommunityStats> GetCommunityStatsAsync(Guid communityId, int meses, CancellationToken ct = default)
    {
        ThrowIfOffline();
        StatsMonthsAsked.Add(meses);
        return Task.FromResult(CommunityStats.TryGetValue(communityId, out var s) ? s : new CommunityStats(
            new StatsPeriodo(meses, "2026-01-01", "2026-01-31", "Enero 2026"), new StatsResumen(0, 0, 0, 0, 0, 0, 0),
            new StatsFamilias(0, 0, 0, 0), [], [], [], [], []));
    }

    public Task<IReadOnlyList<CommunityComparison>> CompareCommunitiesAsync(int meses, CancellationToken ct = default)
    {
        ThrowIfOffline();
        StatsMonthsAsked.Add(meses);
        return Task.FromResult<IReadOnlyList<CommunityComparison>>(Comparison.ToList());
    }

    public Task<IReadOnlyList<CommunityUser>> ListCommunityUsersAsync(Guid communityId, CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult<IReadOnlyList<CommunityUser>>(CommunityUsers.GetValueOrDefault(communityId) ?? []);
    }

    public Task<ChangeAdminResponse> ChangeCommunityAdminAsync(Guid communityId, ChangeAdminRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (request.Pin != SecurityPin)
        {
            PinFailures++;
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "pin_invalid", $"El PIN no es correcto. Le quedan {5 - PinFailures} intentos.");
        }
        AdminChanges.Add((communityId, request));
        CommunityAdmin admin;
        if (request.New is { } n)
        {
            if (Communities.Any(c => c.Admin?.Email == n.Email) || CommunityUsers.Values.SelectMany(u => u).Any(u => u.Email == n.Email))
            {
                throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "validation_error", "Ese correo ya está registrado.");
            }
            admin = new CommunityAdmin(Guid.NewGuid(), n.Name, n.Phone, n.Email, true, "pending");
        }
        else
        {
            var user = CommunityUsers[communityId].Single(u => u.Id == request.UserId);
            admin = new CommunityAdmin(user.Id, user.Name, user.Phone, user.Email, true, "active");
        }
        var i = Communities.FindIndex(c => c.Id == communityId);
        Communities[i] = Communities[i] with { Admin = admin };
        return Task.FromResult(new ChangeAdminResponse(admin, 1));
    }

    public List<(Guid Community, bool Active, SetCommunityActiveRequest Request)> ActiveChanges { get; } = [];

    public Task<CommunitySummary> SetCommunityActiveAsync(Guid communityId, bool active, SetCommunityActiveRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        if (request.Pin != SecurityPin)
        {
            PinFailures++;
            throw new ApiException(System.Net.HttpStatusCode.UnprocessableEntity, "pin_invalid", $"El PIN no es correcto. Le quedan {5 - PinFailures} intentos.");
        }
        ActiveChanges.Add((communityId, active, request));
        var i = Communities.FindIndex(c => c.Id == communityId);
        Communities[i] = Communities[i] with { IsActive = active };
        return Task.FromResult(Communities[i]);
    }

    public Task<HealthResponse> HealthAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(new HealthResponse("ok", "SINAGUA", "v1", DateTimeOffset.UtcNow));
    }

    public Task<DeviceResponse> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        ThrowIfSyncError();
        Registrations.Add(request);
        return Task.FromResult(new DeviceResponse(request.Id, request.Name, "E07", true, CommunityId));
    }

    public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        ThrowIfOtherCommunity();
        ThrowIfSyncError();
        Pushes.Add(request);
        var results = request.Mutations
            .Select(m => Decide?.Invoke(m) ?? new PushResult(m.MutationId, "accepted", null, null))
            .ToList();
        return Task.FromResult(new PushResponse(results, DateTimeOffset.UtcNow));
    }

    public Task<PullResponse> PullAsync(Guid deviceId, long cursor, int limit, CancellationToken ct = default)
    {
        ThrowIfOffline();
        ThrowIfSyncError();
        var page = ServerChanges.Where(c => c.Cursor > cursor && !HiddenEntities.Contains(c.Entity)).OrderBy(c => c.Cursor).Take(limit + 1).ToList();
        var hasMore = page.Count > limit;
        page = page.Take(limit).ToList();
        return Task.FromResult(new PullResponse(page, page.LastOrDefault()?.Cursor ?? cursor, hasMore, DateTimeOffset.UtcNow, Scope));
    }

    private void ThrowIfOtherCommunity()
    {
        if (OtherCommunity)
        {
            throw new ApiException(System.Net.HttpStatusCode.Forbidden, "device_other_community", "Este equipo pertenece a otra comunidad.");
        }
    }

    /// <summary>Comprobantes subidos: gasto → nombre del archivo.</summary>
    public Dictionary<Guid, string> Comprobantes { get; } = [];

    public Task UploadComprobanteAsync(Guid gastoId, Guid deviceId, string filePath, CancellationToken ct = default)
    {
        ThrowIfOffline();
        Comprobantes[gastoId] = Path.GetFileName(filePath);
        return Task.CompletedTask;
    }

    public Task<ComprobanteFile> DownloadComprobanteAsync(Guid gastoId, CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(new ComprobanteFile("%PDF-1.4"u8.ToArray(), "pdf"));
    }

    private void ThrowIfOffline()
    {
        if (Offline)
        {
            throw new HttpRequestException("Sin red");
        }
    }
}
