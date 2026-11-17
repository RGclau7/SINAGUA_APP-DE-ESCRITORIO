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
    bool StartedOffline)
{
    /// <summary>Documentos legales que faltan aceptar (solo se sabe al entrar con internet).</summary>
    public IReadOnlyList<string> PendingLegal { get; init; } = [];
}

public enum SessionEndReason
{
    Logout,
    Idle,
    Deactivated,
    Expired,
    OtherCommunity,
    CommunityInactive,
    /// <summary>Falta aceptar el aviso de privacidad (lo exige el servidor, o sin internet nunca lo aceptó).</summary>
    LegalPending,
}

public record LoginResult(bool Success, UserSession? Session = null, string? Error = null, bool NeedsCode = false)
{
    public static LoginResult Fail(string error) => new(false, Error: error);

    /// <summary>El administrador entra por primera vez en este equipo: falta el código del correo.</summary>
    public static LoginResult Code(string message) => new(false, Error: message, NeedsCode: true);
}
