namespace Sinagua.Core.Api;

public interface ISinaguaApi
{
    bool HasSession { get; }

    Task<HealthResponse> HealthAsync(CancellationToken ct = default);

    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);

    /// <summary>Acepta el aviso de privacidad y, si es administrador, el acuerdo del comité.</summary>
    Task<LegalAcceptResponse> AcceptLegalAsync(LegalAcceptRequest request, CancellationToken ct = default) => throw new NotSupportedException();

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

    /// <summary>Superadministrador: detalle de una comunidad (datos, personas, familias y resumen de reportes).</summary>
    Task<CommunityDetail> GetCommunityAsync(Guid communityId, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: estadísticas de una comunidad (meses: 3, 6 o 12).</summary>
    Task<CommunityStats> GetCommunityStatsAsync(Guid communityId, int meses, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: totales de cada comunidad para compararlas (meses: 3, 6 o 12).</summary>
    Task<IReadOnlyList<CommunityComparison>> CompareCommunitiesAsync(int meses, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: cambia el administrador (pide su PIN de seguridad).</summary>
    Task<ChangeAdminResponse> ChangeCommunityAdminAsync(Guid communityId, ChangeAdminRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: activa o desactiva una comunidad.</summary>
    Task<CommunitySummary> SetCommunityActiveAsync(Guid communityId, bool active, SetCommunityActiveRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: lista de superadministradores.</summary>
    Task<IReadOnlyList<SuperAdminInfo>> GetSuperAdminsAsync(CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: da de alta a otro (pide su PIN de seguridad; al nuevo le llega un PIN por correo).</summary>
    Task<SuperAdminInfo> InviteSuperAdminAsync(InviteSuperAdminRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: corrige nombre, correo o teléfono de un superadministrador (pide su PIN de seguridad).</summary>
    Task<SuperAdminInfo> UpdateSuperAdminAsync(Guid id, UpdateSuperAdminRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: bitácora de superadministradores (30 por página, la más reciente primero).</summary>
    Task<IReadOnlyList<SuperBitacoraEntry>> GetSuperBitacoraAsync(int page, Guid? userId = null, CancellationToken ct = default) => throw new NotSupportedException();

    Task<SecurityPinStatus> GetSecurityPinStatusAsync(CancellationToken ct = default) => throw new NotSupportedException();

    Task<SecurityPinStatus> SetSecurityPinAsync(SetSecurityPinRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Superadministrador: alta por correo de un administrador o cobrador (le llega un PIN).</summary>
    Task<InviteResponse> InviteAsync(Guid communityId, InviteRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Sin sesión: activa una cuenta con el PIN del correo, la contraseña nueva y la foto.</summary>
    Task<ActivateAccountResponse> ActivateAccountAsync(ActivateAccountRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Administrador: autorizaciones recientes, tope y cobradores.</summary>
    Task<AutorizacionesResponse> GetAutorizacionesAsync(CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Administrador: genera el código (se ve una sola vez).</summary>
    Task<AutorizacionInfo> CreateAutorizacionAsync(CreateAutorizacionRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Cobrador: canjea el código para un gasto que pasa el tope (antes de guardarlo).</summary>
    Task<AutorizacionInfo> RedeemAutorizacionAsync(RedeemAutorizacionRequest request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Administrador: cómo aparece la comunidad en la página web pública (requiere conexión).</summary>
    Task<PaginaWebInfo> GetPaginaWebAsync(CancellationToken ct = default) => throw new NotSupportedException();

    Task<PaginaWebInfo> UpdatePaginaWebAsync(PaginaWebUpdate request, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Sube la foto de portada (JPG, PNG o WebP, hasta 2 MB).</summary>
    Task<PaginaWebInfo> UploadFotoComunidadAsync(string filePath, CancellationToken ct = default) => throw new NotSupportedException();

    Task<PaginaWebInfo> DeleteFotoComunidadAsync(CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Mi perfil: datos de la cuenta (solo lectura).</summary>
    Task<PerfilInfo> GetPerfilAsync(CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>La foto que la persona subió al activar su cuenta.</summary>
    Task<byte[]> DownloadFotoPerfilAsync(CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>La foto de portada guardada en el servidor (para verla en el escritorio).</summary>
    Task<byte[]> DownloadFotoComunidadAsync(CancellationToken ct = default) => throw new NotSupportedException();
}
