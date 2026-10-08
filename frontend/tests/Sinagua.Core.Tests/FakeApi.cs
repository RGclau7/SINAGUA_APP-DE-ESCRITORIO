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

        CurrentToken = "token-" + Guid.NewGuid();
        return Task.FromResult(new LoginResponse(CurrentToken, "Bearer", DateTimeOffset.UtcNow.AddHours(12), 30, entry.User));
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
