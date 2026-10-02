namespace Sinagua.Core.Audit;

/// <summary>
/// Copia local de un registro de la bitácora del servidor (solo lectura). Se descarga con la
/// sincronización para consultarla sin conexión.
/// </summary>
public class AuditEntry
{
    /// <summary>Id del registro en el servidor.</summary>
    public long Id { get; set; }

    /// <summary>Fecha en UTC, como texto ISO ordenable.</summary>
    public string CreatedAt { get; set; } = "";

    public string Action { get; set; } = "";

    public string Label { get; set; } = "";

    public string Category { get; set; } = "";

    public string? Entity { get; set; }

    public string? EntityId { get; set; }

    public Guid? UserId { get; set; }

    public string? UserName { get; set; }

    public string? DeviceId { get; set; }

    public string? DataJson { get; set; }

    public string? Hash { get; set; }

    public DateTimeOffset CreatedAtValue => DateTimeOffset.Parse(CreatedAt, System.Globalization.CultureInfo.InvariantCulture);
}
