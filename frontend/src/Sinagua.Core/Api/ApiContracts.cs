using System.Text.Json;

namespace Sinagua.Core.Api;

// Contrato de la API v1. Los nombres se serializan en snake_case (ver JsonDefaults).

public record ApiEnvelope<T>(T Data);

public record ApiErrorBody(string Code, string Message, JsonElement? Details);

public record ApiErrorEnvelope(ApiErrorBody Error);

public record HealthResponse(string Status, string App, string ApiVersion, DateTimeOffset Time);

public record LoginRequest(string Email, string Password, Guid? DeviceId, string? TwoFactorCode = null);

public record CommunityInfo(Guid Id, string Name);

public record UserInfo(Guid Id, string Name, string Email, IReadOnlyList<string> Roles, string? Panel, CommunityInfo? Community);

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
    int FamiliasCount = 0,
    CommunityReportesResumen? Reportes = null);

/// <summary>Cuántas personas del comité tiene la comunidad.</summary>
public record CommunityPeople(int Administradores, int Cobradores, int Pendientes, int Inactivos);

/// <summary>Reportes de la app por estado.</summary>
public record CommunityReportesResumen(int Total, int Recibidos, int EnRevision, int Resueltos);

/// <summary>Reporte que una familia mandó desde la app (queja, falla o sugerencia).</summary>
public record ReporteApp(
    Guid Id,
    string Tipo,
    string TipoTexto,
    string Descripcion,
    string? Ubicacion,
    double? Latitud,
    double? Longitud,
    bool TieneFoto,
    string Estado,
    string? Respuesta = null,
    string? RespondidoPor = null,
    DateTimeOffset? RespondidoAt = null,
    DateTimeOffset? CreatedAt = null,
    ReporteUltimoMensaje? UltimoMensaje = null,
    string? Familia = null,
    string? Domicilio = null);

public record ReporteUltimoMensaje(string Autor, string Texto, DateTimeOffset? CreatedAt);

/// <summary>Un mensaje de la conversación de un reporte; Autor es "familia" o "personal".</summary>
public record ReporteMensajeApp(Guid Id, Guid ReporteId, string Autor, Guid? UserId, string? Nombre, string Texto, DateTimeOffset? CreatedAt);

/// <summary>Cambiar administrador: a quién, el PIN de seguridad y qué pasa con el anterior ("deactivate" o "cobrador").</summary>
public record ChangeAdminRequest(Guid UserId, string Pin, string Previous);

public record ChangeAdminResponse(CommunityAdmin Admin, int PreviousCount);

public record SecurityPinStatus(bool IsSet);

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
