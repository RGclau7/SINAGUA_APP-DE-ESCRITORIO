using System.Text.Json;

namespace Sinagua.Core.Api;

// Contrato de la API v1. Los nombres se serializan en snake_case (ver JsonDefaults).

public record ApiEnvelope<T>(T Data);

public record ApiErrorBody(string Code, string Message, JsonElement? Details);

public record ApiErrorEnvelope(ApiErrorBody Error);

public record HealthResponse(string Status, string App, string ApiVersion, DateTimeOffset Time);

public record LoginRequest(string Email, string Password, Guid? DeviceId, string? TwoFactorCode = null);

public record CommunityInfo(Guid Id, string Name);

public record UserInfo(Guid Id, string Name, string Email, IReadOnlyList<string> Roles, string? Panel, CommunityInfo? Community,
    IReadOnlyList<string>? LegalPendiente = null);

/// <summary>Documentos legales que la cuenta debe aceptar (POST legal/aceptar).</summary>
public static class LegalDocs
{
    public const string Aviso = "aviso_privacidad";
    public const string Acuerdo = "acuerdo_encargo";
}

public record LegalAcceptRequest(IReadOnlyList<string> Documentos);

public record LegalAcceptResponse(IReadOnlyList<string> LegalPendiente);

public record LoginResponse(string Token, string TokenType, DateTimeOffset? ExpiresAt, int IdleTimeoutMinutes, UserInfo User);

public record RegisterDeviceRequest(Guid Id, string Name);

public record CommunitySummary(
    Guid Id,
    string Name,
    string? State,
    string? Municipality,
    string? Locality,
    string? ContactPhone,
    string? ContactEmail,
    bool IsActive,
    string? Zone = null,
    int UsersCount = 0,
    CommunityAdmin? Admin = null);

/// <summary>Administrador asignado a una comunidad (en la tabla del superadministrador).</summary>
public record CommunityAdmin(Guid Id, string Name, string? Phone, string Email, bool IsActive = true, string? Status = null);

/// <summary>Persona de una comunidad (para elegir al nuevo administrador).</summary>
public record CommunityUser(Guid Id, string Name, string? Phone, string Email, string? Role, bool IsActive, string? Status = null);

/// <summary>Superadministrador: detalle de una comunidad (sin movimientos de dinero).</summary>
public record CommunityDetail(
    Guid Id,
    string Name,
    string? State,
    string? Municipality,
    string? Locality,
    string? ContactPhone,
    string? ContactEmail,
    bool IsActive,
    string? Zone = null,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? DeactivatedAt = null,
    int UsersCount = 0,
    CommunityAdmin? Admin = null,
    CommunityPeople? People = null,
    int FamiliasCount = 0);

/// <summary>Cuántas personas del comité tiene la comunidad.</summary>
public record CommunityPeople(int Administradores, int Cobradores, int Pendientes, int Inactivos);

/// <summary>Superadministrador: estadísticas de una comunidad en los últimos meses (solo totales).</summary>
public record CommunityStats(
    StatsPeriodo Periodo,
    StatsResumen Resumen,
    StatsFamilias Familias,
    IReadOnlyList<StatsMes> Meses,
    IReadOnlyList<StatsFondo> Fondos,
    IReadOnlyList<StatsGastoFondo> GastosPorFondo,
    IReadOnlyList<StatsCobrador> Cobradores,
    IReadOnlyList<StatsDeudor> Deudores);

public record StatsPeriodo(int Meses, string Desde, string Hasta, string Texto);

/// <summary>Cuotas cobradas, ingresos extras y gastos del periodo; saldo, por cobrar y adeudo vencido de hoy.</summary>
public record StatsResumen(long SaldoCents, long CuotasCents, long ExtrasCents, long GastadoCents, int Recibos, long PorCobrarCents, long VencidoCents);

public record StatsFamilias(int Total, int AlCorriente, int ConAdeudo, int PorcentajeAlCorriente);

public record StatsMes(int Year, int Month, string Label, long CuotasCents, long ExtrasCents, long GastadoCents);

public record StatsFondo(string Nombre, long SaldoCents);

public record StatsGastoFondo(string Nombre, long GastadoCents, int Gastos);

public record StatsCobrador(string Nombre, long CobradoCents, int Recibos);

public record StatsDeudor(string Familia, string? Domicilio, int Cargos, long AdeudoCents);

/// <summary>Superadministrador: una comunidad en la tabla para comparar.</summary>
public record CommunityComparison(
    Guid Id,
    string Name,
    string? Municipality,
    bool IsActive,
    int Familias,
    int AlCorriente,
    int PorcentajeAlCorriente,
    long CobradoMesCents,
    long CuotasCents,
    long ExtrasCents,
    long GastadoCents,
    long SaldoCents,
    long VencidoCents);

/// <summary>
/// Cambiar administrador: a quién (UserId de alguien registrado, o New con los datos de una persona
/// que aún no está en la app), el PIN de seguridad y qué pasa con el anterior ("deactivate" o "cobrador").
/// </summary>
public record ChangeAdminRequest(Guid? UserId, string Pin, string Previous, NewAdminRequestData? New = null);

/// <summary>Nuevo administrador que no está registrado: le llega un PIN por correo para activar su cuenta.</summary>
public record NewAdminRequestData(string Name, string Email, string? Phone);

/// <summary>Activar o desactivar comunidad: PIN de seguridad; para desactivar, también motivo y el nombre escrito.</summary>
public record SetCommunityActiveRequest(string Pin, string? Motivo = null, string? ConfirmName = null);

public record ChangeAdminResponse(CommunityAdmin Admin, int PreviousCount);

public record SecurityPinStatus(bool IsSet);

/// <summary>Un superadministrador de la lista. Status: "active", "pending" (falta activar con el PIN del correo) o "inactive".</summary>
public record SuperAdminInfo(Guid Id, string Name, string Email, string Status, bool IsMe, string? Phone = null, IReadOnlyList<string>? Permisos = null);

/// <summary>Permisos que se dan o se quitan a cada superadministrador (ver la lista de comunidades siempre se puede).</summary>
public static class SuperPermisos
{
    public const string ComunidadesAlta = "comunidades.alta";
    public const string ComunidadesAdministrador = "comunidades.administrador";
    public const string ComunidadesActivar = "comunidades.activar";
    public const string Estadisticas = "estadisticas";
    public const string SuperAdmins = "superadmins";
    public const string Bitacora = "bitacora";

    /// <summary>En el orden en que se muestran, con cómo se le explica a la persona.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Todos =
    [
        (ComunidadesAlta, "Dar de alta comunidades"),
        (ComunidadesAdministrador, "Cambiar al administrador de una comunidad e invitar a su gente"),
        (ComunidadesActivar, "Activar y desactivar comunidades"),
        (Estadisticas, "Ver estadísticas y comparar comunidades"),
        (SuperAdmins, "Agregar superadministradores y editar sus datos y permisos"),
        (Bitacora, "Ver la bitácora de superadministradores"),
    ];
}

/// <summary>Un registro de la bitácora de superadministradores.</summary>
public record SuperBitacoraEntry(long Id, DateTimeOffset? CreatedAt, string Action, string Label, Guid? UserId, string? UserName, string? CommunityName, string? Detail);

/// <summary>Alta de otro superadministrador: nombre, correo y el PIN de seguridad de quien lo da de alta.</summary>
public record InviteSuperAdminRequest(string Name, string Email, string Pin, IReadOnlyList<string> Permisos, string? Phone = null);

/// <summary>Corregir los datos de un superadministrador (el propio o el de otro): pide el PIN de seguridad.</summary>
public record UpdateSuperAdminRequest(string Name, string Email, string? Phone, string Pin, IReadOnlyList<string> Permisos);

/// <summary>Alta por correo: nombre, correo y rol ("administrador" o "cobrador").</summary>
public record InviteRequest(string Name, string Email, string Role);

public record InviteResponse(Guid Id, string Name, string Email, string? Role, string Status, int ExpiresHours);

/// <summary>Primer acceso con el PIN del correo: contraseña nueva y foto (ruta del archivo).</summary>
/// <summary>DeviceId: el equipo desde el que se activa queda de confianza (no pide el código del correo al entrar ahí).</summary>
public record ActivateAccountRequest(string Email, string Pin, string Password, string PasswordConfirmation, string PhotoPath, Guid? DeviceId = null);

public record ActivateAccountResponse(bool Activated, string Email, string Name);

public record SetSecurityPinRequest(string Password, string Pin, string PinConfirmation);

public record NewAdminRequest(
    string GivenNames,
    string PaternalSurname,
    string? MaternalSurname,
    string Phone,
    string Address,
    string Email,
    string? Password);

public record CreateCommunityRequest(
    string Name,
    string State,
    string Municipality,
    string Locality,
    string ContactPhone,
    string? ContactEmail,
    NewAdminRequest Admin,
    string? Zone = null);

public record DeviceResponse(Guid Id, string Name, string ReceiptPrefix, bool IsActive, Guid CommunityId);

public record PushMutation(
    Guid MutationId,
    string Entity,
    Guid EntityId,
    string Op,
    JsonElement Payload,
    DateTimeOffset OccurredAt);

public record PushRequest(Guid DeviceId, IReadOnlyList<PushMutation> Mutations);

public record SyncNotice(string Code, string Message);

public record PushResult(Guid MutationId, string Status, string? Code, string? Message, IReadOnlyList<SyncNotice>? Notices = null)
{
    public bool Accepted => Status == "accepted";
}

public record PushResponse(IReadOnlyList<PushResult> Results, DateTimeOffset ServerTime);

public record ServerChange(long Cursor, string Entity, Guid EntityId, string Op, JsonElement? Payload, DateTimeOffset ChangedAt);

public record PullResponse(IReadOnlyList<ServerChange> Changes, long NextCursor, bool HasMore, DateTimeOffset ServerTime, string? Scope = null);

/// <summary>Comprobante descargado: contenido y extensión (jpg, png o pdf).</summary>
public record ComprobanteFile(byte[] Content, string Extension);

/// <summary>Autorización de un gasto del cobrador que pasa el tope (Fase 3).</summary>
public record AutorizacionInfo(
    Guid Id,
    Guid CobradorId,
    string? Cobrador,
    long MaxAmountCents,
    string? Motivo,
    string Estado,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? CreatedAt,
    string? AutorizadoPor,
    DateTimeOffset? UsedAt,
    long? UsedAmountCents,
    Guid? GastoId,
    string? Codigo = null);

public record CobradorOption(Guid Id, string Name);

public record AutorizacionesResponse(long? TopeEgresoCents, IReadOnlyList<CobradorOption> Cobradores, IReadOnlyList<AutorizacionInfo> Autorizaciones);

public record CreateAutorizacionRequest(Guid CobradorId, long MaxAmountCents, string? Motivo);

public record RedeemAutorizacionRequest(string Codigo, Guid GastoId, long AmountCents);

/// <summary>Mi perfil (GET perfil): datos de la cuenta y si tiene la foto que subió al activarla. Solo lectura.</summary>
public record PerfilInfo(string Name, string? GivenNames, string? PaternalSurname, string? MaternalSurname, string Email,
    string? Phone, string? Address, string? Role, string? Community, DateTimeOffset? ActivatedAt, DateTimeOffset? LastLoginAt, bool TieneFoto);

/// <summary>Página web pública: si la comunidad publica sus totales, su pin en el mapa y si tiene foto (de GET/PATCH /ajustes).</summary>
public record PaginaWebInfo(string Name, bool PublicarWeb, double? Lat, double? Lng, bool TieneFoto, string? PaginaWeb);

public record PaginaWebUpdate(bool PublicarWeb, double? Lat, double? Lng);
