namespace Sinagua.Core.Auth;

public static class Panels
{
    public const string SuperAdmin = "superadministrador";
    public const string Admin = "administrador";
    public const string Cobrador = "cobrador";

    /// <summary>Roles que usan la app de escritorio. Habitante y público tendrán sus propios clientes.</summary>
    public static readonly IReadOnlySet<string> Desktop = new HashSet<string> { SuperAdmin, Admin, Cobrador };
}

/// <summary>Sesión abierta en la app.</summary>
public record UserSession(
    Guid UserId,
    string Name,
    string Email,
    string Panel,
    IReadOnlyList<string> Roles,
    Guid? CommunityId,
    string? CommunityName,
    bool StartedOffline);

public enum SessionEndReason
{
    Logout,
    Idle,
    Deactivated,
    Expired,
    OtherCommunity,
    CommunityInactive,
}

public record LoginResult(bool Success, UserSession? Session = null, string? Error = null)
{
    public static LoginResult Fail(string error) => new(false, Error: error);
}
