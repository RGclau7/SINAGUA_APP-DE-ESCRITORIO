using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Sinagua.Core.Data;

namespace Sinagua.Core.Padron;

/// <summary>
/// Base de los registros del padrón (M4). Nada se borra: la baja es <see cref="IsActive"/> = false
/// con fecha y motivo. Se sincronizan como catálogo: en conflicto gana el servidor.
/// </summary>
public abstract class PadronRecord : SyncableEntity
{
    public bool IsActive { get; set; } = true;

    public DateTimeOffset? DeactivatedAt { get; set; }

    public string? DeactivationReason { get; set; }

    /// <summary>Versión del servidor sobre la que se hizo la edición (updated_at del servidor).</summary>
    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }

    /// <summary>La persona aceptó dar de baja aunque haya adeudo; solo viaja en la mutación.</summary>
    [NotMapped]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ConfirmDebt { get; set; }
}

/// <summary>Domicilio. Puede tener varias familias (la cuota es por familia).</summary>
public class LocalVivienda : PadronRecord
{
    public const string Entity = "viviendas";

    public override string SyncEntityName => Entity;

    /// <summary>Calle y número.</summary>
    public string Address { get; set; } = "";

    /// <summary>Barrio o colonia.</summary>
    public string? Neighborhood { get; set; }

    /// <summary>Referencia para encontrarla ("frente a la capilla").</summary>
    public string? Reference { get; set; }

    /// <summary>Paquete de la casa (id de uno de los paquetes de la comunidad): cuántas familias caben y la cuota.</summary>
    public string? PaqueteId { get; set; }

    /// <summary>Domicilio normalizado para reconocerlo aunque se escriba distinto; no viaja al servidor.</summary>
    [JsonIgnore]
    public string AddressKey { get; set; } = "";

    [JsonIgnore]
    public string Label => string.IsNullOrEmpty(Neighborhood) ? Address : $"{Address}, {Neighborhood}";
}

/// <summary>Familia que vive en una vivienda; a ella se le cobra la cuota.</summary>
public class LocalFamilia : PadronRecord
{
    public const string Entity = "familias";

    public override string SyncEntityName => Entity;

    public Guid ViviendaId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>Titular: el integrante que responde por la cuota.</summary>
    public Guid? HeadId { get; set; }

    /// <summary>Cuota mensual de este titular si es distinta de la normal (casas que pagan más).</summary>
    public long? CuotaEspecialCents { get; set; }

    /// <summary>
    /// Correo de la familia. Al sincronizar, el servidor le envía ahí su PIN (único por familia),
    /// que con este correo será su entrada en la app móvil. El PIN nunca llega al escritorio.
    /// </summary>
    public string? Email { get; set; }

    /// <summary>Cuándo salió por correo su PIN (lo dice el servidor; null = todavía no).</summary>
    [JsonIgnore]
    public DateTimeOffset? PinSentAt { get; set; }

    /// <summary>Pedir al servidor que le envíe de nuevo su PIN (uno nuevo); solo viaja en la mutación.</summary>
    [NotMapped]
    [JsonPropertyName("resend_pin")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ResendPin { get; set; }
}

/// <summary>Persona de la comunidad, integrante de una familia. El teléfono es opcional.</summary>
public class LocalHabitante : PadronRecord
{
    public const string Entity = "habitantes";

    public override string SyncEntityName => Entity;

    public Guid FamiliaId { get; set; }

    /// <summary>Nombre completo (para mostrar y buscar).</summary>
    public string Name { get; set; } = "";

    public string GivenNames { get; set; } = "";

    public string PaternalSurname { get; set; } = "";

    public string? MaternalSurname { get; set; }

    public string? Phone { get; set; }
}
