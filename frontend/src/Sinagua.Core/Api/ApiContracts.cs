using System.Text.Json;

namespace Sinagua.Core.Api;

// Contrato de la API v1. Los nombres se serializan en snake_case (ver JsonDefaults).

public record ApiEnvelope<T>(T Data);

public record ApiErrorBody(string Code, string Message, JsonElement? Details);

public record ApiErrorEnvelope(ApiErrorBody Error);

public record HealthResponse(string Status, string App, string ApiVersion, DateTimeOffset Time);

public record LoginRequest(string Email, string Password, Guid? DeviceId);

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
    bool IsActive);

public record NewAdminRequest(
    string GivenNames,
    string PaternalSurname,
    string? MaternalSurname,
    string Phone,
    string Address,
    string Email,
    string Password);

public record CreateCommunityRequest(
    string Name,
    string State,
    string Municipality,
    string Locality,
    string ContactPhone,
    string? ContactEmail,
    NewAdminRequest Admin);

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
