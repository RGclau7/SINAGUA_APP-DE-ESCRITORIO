using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;

namespace Sinagua.Core.Cuotas;

/// <summary>Cuota mensual por familia, vigente desde un mes (M5). Montos en centavos.</summary>
public class LocalCuota : SyncableEntity
{
    public const string Entity = "cuotas";

    public override string SyncEntityName => Entity;

    public long AmountCents { get; set; }

    /// <summary>Primer día del mes desde el que aplica, "2026-11-01".</summary>
    public string ValidFrom { get; set; } = "";

    public string? Note { get; set; }

    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }
}

/// <summary>Mes al que se le generaron cargos; guarda el monto con que se generó.</summary>
public class LocalPeriodo : SyncableEntity
{
    public const string Entity = "periodos";

    public override string SyncEntityName => Entity;

    public int Year { get; set; }

    public int Month { get; set; }

    public Guid CuotaId { get; set; }

    public long AmountCents { get; set; }

    /// <summary>Meses que cubre (1 si se cobra cada mes).</summary>
    public int Meses { get; set; } = 1;

    [JsonPropertyName("base_updated_at")]
    public string? ServerUpdatedAt { get; set; }

    [JsonIgnore]
    public string Label => Comunidad.Calendario.Label(Year, Month, Meses);
}

/// <summary>
/// Lo que una familia debe: la cuota de un mes (la crea la generación del mes, aquí y en el
/// servidor con el mismo id) o una multa con su motivo. Movimiento: no se edita, solo se anula.
/// </summary>
public class LocalCargo : VoidableMovement
{
    public const string Entity = "cargos";

    public const string Cuota = "cuota";

    public const string Multa = "multa";

    public override string SyncEntityName => Entity;

    /// <summary>Mes generado al que pertenece (null en las multas).</summary>
    public Guid? PeriodoId { get; set; }

    public string Concept { get; set; } = Cuota;

    /// <summary>Motivo de la multa.</summary>
    public string? Description { get; set; }

    [JsonIgnore]
    public bool IsMulta => Concept == Multa;

    public Guid FamiliaId { get; set; }

    public int Year { get; set; }

    public int Month { get; set; }

    public long AmountCents { get; set; }

    /// <summary>Meses que cubre la cuota (1 si se cobra cada mes).</summary>
    public int Meses { get; set; } = 1;
}

public static class Months
{
    private static readonly string[] Names = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public static string Name(int month) => Names[month - 1];

    /// <summary>"octubre 2026"</summary>
    public static string Label(int year, int month) => $"{Names[month - 1]} {year}";

    public static string Capitalized(int year, int month)
    {
        var label = Label(year, month);
        return char.ToUpperInvariant(label[0]) + label[1..];
    }

    /// <summary>"2026-11-01" o "2026-11" → (2026, 11).</summary>
    public static (int Year, int Month) Parse(string date)
        => (int.Parse(date[..4], CultureInfo.InvariantCulture), int.Parse(date[5..7], CultureInfo.InvariantCulture));

    public static string FirstDay(int year, int month) => $"{year:D4}-{month:D2}-01";
}

/// <summary>
/// Identificadores de periodos y cargos derivados de la comunidad, el mes y la familia (UUID v5,
/// RFC 4122), iguales a los del servidor: dos equipos que generan el mismo mes sin conexión
/// producen los mismos cargos.
/// </summary>
public static class CuotaIds
{
    /// <summary>El mismo que CuotasService::UUID_NAMESPACE en el servidor.</summary>
    public static readonly Guid Namespace = Guid.Parse("0f3c7f0e-5b8a-4d3e-9a51-6e2b1c9d4a70");

    public static Guid Periodo(Guid communityId, int year, int month)
        => V5(Namespace, $"periodo:{communityId:D}:{year:D4}-{month:D2}");

    public static Guid Cargo(Guid periodoId, Guid familiaId) => V5(Namespace, $"cargo:{periodoId:D}:{familiaId:D}");

    public static Guid V5(Guid ns, string name)
    {
        var nsBytes = Convert.FromHexString(ns.ToString("N"));
        var hash = SHA1.HashData([.. nsBytes, .. Encoding.UTF8.GetBytes(name)]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return Guid.ParseExact(Convert.ToHexString(hash, 0, 16).ToLowerInvariant(), "N");
    }
}
