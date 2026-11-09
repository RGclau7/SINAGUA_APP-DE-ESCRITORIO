using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Sinagua.Core.Data;

namespace Sinagua.Core.Users;

/// <summary>
/// Copia local de un usuario de la comunidad (solo para quien gestiona usuarios).
/// Se edita sin conexión y se sincroniza como "usuarios"; en conflicto gana el servidor.
/// </summary>
public class LocalUser : SyncableEntity
{
    public const string Entity = "usuarios";

    public override string SyncEntityName => Entity;

    /// <summary>Nombre completo (para mostrar y buscar); se arma con nombre(s) y apellidos.</summary>
    public string Name { get; set; } = "";

    public string GivenNames { get; set; } = "";

    public string PaternalSurname { get; set; } = "";

    public string? MaternalSurname { get; set; }

    public string Phone { get; set; } = "";

    public string Address { get; set; } = "";

    public string Email { get; set; } = "";

    public string Role { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <summary>Dado de alta por correo y todavía sin activar su cuenta con el PIN.</summary>
    [JsonIgnore]
    public bool IsPending { get; set; }

    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>Versión del servidor sobre la que se hizo la edición (updated_at del servidor).</summary>
    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }

    /// <summary>Hash bcrypt de una contraseña nueva; solo viaja en la mutación, no se guarda en la tabla.</summary>
    [NotMapped]
    [JsonPropertyName("password_hash")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PasswordHash { get; set; }
}
