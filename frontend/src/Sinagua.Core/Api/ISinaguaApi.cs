namespace Sinagua.Core.Api;

public interface ISinaguaApi
{
    bool HasSession { get; }

    Task<HealthResponse> HealthAsync(CancellationToken ct = default);

    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);

    Task LogoutAsync(CancellationToken ct = default);

    Task<DeviceResponse> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct = default);

    Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default);

    Task<PullResponse> PullAsync(Guid deviceId, long cursor, int limit, CancellationToken ct = default);

    /// <summary>Sube la foto o el PDF del comprobante de un gasto ya sincronizado.</summary>
    Task UploadComprobanteAsync(Guid gastoId, Guid deviceId, string filePath, CancellationToken ct = default);

    /// <summary>Descarga el comprobante de un gasto (para verlo en otro equipo).</summary>
    Task<ComprobanteFile> DownloadComprobanteAsync(Guid gastoId, CancellationToken ct = default);

    /// <summary>Solo superadministrador; requiere conexión.</summary>
    Task<IReadOnlyList<CommunitySummary>> ListCommunitiesAsync(CancellationToken ct = default);

    /// <summary>Solo superadministrador; requiere conexión.</summary>
    Task<CommunitySummary> CreateCommunityAsync(CreateCommunityRequest request, CancellationToken ct = default);

    /// <summary>Superadministrador: personas de una comunidad (para elegir al nuevo administrador).</summary>
    Task<IReadOnlyList<CommunityUser>> ListCommunityUsersAsync(Guid communityId, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: cambia el administrador (pide su PIN de seguridad).</summary>
    Task<ChangeAdminResponse> ChangeCommunityAdminAsync(Guid communityId, ChangeAdminRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: activa o desactiva una comunidad.</summary>
    Task<CommunitySummary> SetCommunityActiveAsync(Guid communityId, bool active, CancellationToken ct = default) => throw new NotSupportedException();

    Task<SecurityPinStatus> GetSecurityPinStatusAsync(CancellationToken ct = default) => throw new NotSupportedException();

    Task<SecurityPinStatus> SetSecurityPinAsync(SetSecurityPinRequest request, CancellationToken ct = default) => throw new NotSupportedException();
}
