namespace Sinagua.Core.Auth;

/// <summary>
/// Credencial de un usuario que ya inició sesión en línea en este equipo. Permite entrar
/// sin red. Solo guarda el hash de la contraseña, nunca la contraseña.
/// </summary>
public class LocalCredential
{
    public Guid UserId { get; set; }

    public required string Email { get; set; }

    public required string Name { get; set; }

    public Guid? CommunityId { get; set; }

    public string? CommunityName { get; set; }

    /// <summary>Roles separados por coma, tal como los devolvió la API.</summary>
    public string Roles { get; set; } = "";

    public required string Panel { get; set; }

    public required string PasswordHash { get; set; }

    public int FailedAttempts { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset LastOnlineLoginAt { get; set; }
}
