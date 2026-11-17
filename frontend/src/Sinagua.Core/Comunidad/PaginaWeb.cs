using System.Globalization;
using System.Text.RegularExpressions;

namespace Sinagua.Core.Comunidad;

/// <summary>
/// Reglas de la página web pública que el escritorio revisa antes de mandar al servidor: la
/// ubicación (pegada de Google Maps o escrita como "21.15, -100.93") y la foto de portada.
/// </summary>
public static partial class PaginaWeb
{
    public const long FotoMaxBytes = 2 * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, string> FotoTypes = new Dictionary<string, string>
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
    };

    /// <summary>
    /// Lee la ubicación de lo que pegue la persona: "21.1561, -100.9312", un enlace de Google Maps
    /// (con "@lat,lng" o "q=lat,lng") o "!3dlat!4dlng". Vacío = sin ubicación.
    /// </summary>
    public static bool TryParseUbicacion(string? text, out double? lat, out double? lng)
    {
        lat = lng = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var t = Uri.UnescapeDataString(text.Trim());
        var m = PinRegex().Match(t);
        if (!m.Success)
        {
            m = AtRegex().Match(t);
        }
        if (!m.Success)
        {
            m = PairRegex().Match(t);
        }
        if (!m.Success
            || !double.TryParse(m.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var la)
            || !double.TryParse(m.Groups["lng"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ln)
            || la is < -90 or > 90 || ln is < -180 or > 180)
        {
            return false;
        }

        lat = Math.Round(la, 6);
        lng = Math.Round(ln, 6);
        return true;
    }

    /// <summary>Enlace corto de "Compartir" de Google Maps (maps.app.goo.gl/…, goo.gl/maps/…).</summary>
    public static bool EsEnlaceCorto(string? text)
        => Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
           && (u.Host == "maps.app.goo.gl" || (u.Host == "goo.gl" && u.AbsolutePath.StartsWith("/maps", StringComparison.Ordinal)));

    private static bool EsDeGoogle(Uri u) => u.Scheme == Uri.UriSchemeHttps
        && (u.Host is "maps.app.goo.gl" or "goo.gl" or "maps.google.com" or "www.google.com" or "google.com" or "www.google.com.mx" or "maps.google.com.mx" or "consent.google.com");

    /// <summary>
    /// Sigue el enlace corto de Google Maps (solo a direcciones de Google, máximo 6 saltos) y saca
    /// la ubicación de la dirección final o, si no viene ahí, de la página. null = no se pudo.
    /// </summary>
    public static async Task<(double Lat, double Lng)?> ResolverEnlaceCortoAsync(HttpClient http, string text, CancellationToken ct = default)
    {
        if (!EsEnlaceCorto(text))
        {
            return null;
        }

        var url = new Uri(text.Trim());
        for (var salto = 0; salto < 6; salto++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (SINAGUA)");
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } loc)
            {
                var next = loc.IsAbsoluteUri ? loc : new Uri(url, loc);
                if (!EsDeGoogle(next))
                {
                    return null;
                }
                if (TryParseUbicacion(next.ToString(), out var la, out var ln) && la is { } a && ln is { } b)
                {
                    return (a, b);
                }
                url = next;
                continue;
            }
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            // La página final a veces trae la ubicación en su contenido (se leen hasta 1 MB).
            var bytes = new byte[1024 * 1024];
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            var total = 0;
            int n;
            while (total < bytes.Length && (n = await stream.ReadAsync(bytes.AsMemory(total), ct)) > 0)
            {
                total += n;
            }
            var html = System.Text.Encoding.UTF8.GetString(bytes, 0, total);
            var m = PinRegex().Match(html);
            if (!m.Success)
            {
                m = AtRegex().Match(html);
            }
            if (!m.Success)
            {
                m = CenterRegex().Match(html);
            }
            if (m.Success && TryParseUbicacion($"{m.Groups["lat"].Value}, {m.Groups["lng"].Value}", out var la2, out var ln2) && la2 is { } c && ln2 is { } d)
            {
                return (c, d);
            }
            return null;
        }
        return null;
    }

    public static string FormatUbicacion(double? lat, double? lng)
        => lat is { } la && lng is { } ln ? string.Create(CultureInfo.InvariantCulture, $"{la:0.######}, {ln:0.######}") : "";

    /// <summary>Error de la foto elegida, o null si se puede subir.</summary>
    public static string? ValidateFoto(string path, long bytes)
    {
        if (!FotoTypes.ContainsKey(Path.GetExtension(path).ToLowerInvariant()))
        {
            return "Elija una foto JPG, PNG o WebP.";
        }
        if (bytes > FotoMaxBytes)
        {
            return "La foto pesa más de 2 MB. Elija otra o tómela con menor calidad.";
        }
        return bytes == 0 ? "Ese archivo está vacío." : null;
    }

    /// <summary>Iniciales de la portada sin foto ("San Isidro" → "SI"; se omiten "de", "la"…).</summary>
    public static string Iniciales(string nombre)
    {
        string[] menores = ["de", "del", "la", "las", "los", "el", "y"];
        var palabras = nombre.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => char.IsLetter(p[0]) && !menores.Contains(p.ToLowerInvariant())).ToList();
        if (palabras.Count == 0)
        {
            return "?";
        }
        return string.Concat(palabras.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    /// <summary>
    /// Tono (0–359) del color de la portada sin foto. Es la misma cuenta que hace la página web,
    /// para que la vista previa del escritorio salga del mismo color.
    /// </summary>
    public static int Tono(string nombre)
    {
        uint h = 0;
        foreach (var c in nombre.Trim().ToLowerInvariant())
        {
            h = unchecked(h * 31 + c);
        }
        return (int)(h % 360);
    }

    [GeneratedRegex(@"center=(?<lat>-?\d{1,2}\.\d+)(?:%2C|,)(?<lng>-?\d{1,3}\.\d+)")]
    private static partial Regex CenterRegex();

    [GeneratedRegex(@"!3d(?<lat>-?\d+(?:\.\d+)?)!4d(?<lng>-?\d+(?:\.\d+)?)")]
    private static partial Regex PinRegex();

    [GeneratedRegex(@"[@=](?<lat>-?\d{1,2}(?:\.\d+)?),\s*(?<lng>-?\d{1,3}(?:\.\d+)?)")]
    private static partial Regex AtRegex();

    [GeneratedRegex(@"^\s*\(?\s*(?<lat>-?\d{1,2}(?:\.\d+)?)\s*[,;\s]\s*(?<lng>-?\d{1,3}(?:\.\d+)?)\s*\)?\s*$")]
    private static partial Regex PairRegex();
}
