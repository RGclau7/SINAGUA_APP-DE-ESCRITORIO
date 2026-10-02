using System.Text.Json.Serialization;
using Sinagua.Core.Data;

namespace Sinagua.Core.Movements;

/// <summary>
/// Base de los movimientos de dinero (pagos, gastos, ingresos, entregas): se crean una vez y,
/// si hace falta, se anulan con motivo. Nunca se borran ni se editan.
/// </summary>
public abstract class VoidableMovement : SyncableEntity
{
    public DateTimeOffset? VoidedAt { get; set; }

    public Guid? VoidedBy { get; set; }

    [JsonPropertyName("void_reason")]
    public string? VoidReason { get; set; }

    [JsonIgnore]
    public bool IsVoided => VoidedAt is not null;
}
