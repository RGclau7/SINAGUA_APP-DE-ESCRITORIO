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
}
