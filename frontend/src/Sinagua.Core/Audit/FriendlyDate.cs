using System.Globalization;

namespace Sinagua.Core.Audit;

/// <summary>Fechas fáciles de leer: "Hoy 10:32", "Ayer 18:05", "Lunes 09:00", "1 oct, 10:32".</summary>
public static class FriendlyDate
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-MX");

    public static string Short(DateTimeOffset when, DateTimeOffset now)
    {
        var local = when.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var days = (today - local.Date).Days;
        var time = local.ToString("HH:mm", Es);

        return days switch
        {
            0 => $"Hoy {time}",
            1 => $"Ayer {time}",
            > 1 and < 7 => $"{Capitalize(local.ToString("dddd", Es))} {time}",
            _ when local.Year == today.Year => $"{local.ToString("d MMM", Es).TrimEnd('.')}, {time}",
            _ => $"{local.ToString("d MMM yyyy", Es).Replace(".", "")}, {time}",
        };
    }

    /// <summary>"Hoy a las 10:32 · jueves 1 de octubre de 2026".</summary>
    public static string Long(DateTimeOffset when, DateTimeOffset now)
    {
        var local = when.ToLocalTime();
        var full = local.ToString("dddd d 'de' MMMM 'de' yyyy", Es);
        var days = (now.ToLocalTime().Date - local.Date).Days;
        var prefix = days switch
        {
            0 => "Hoy",
            1 => "Ayer",
            _ => null,
        };

        return prefix is null
            ? $"{Capitalize(full)} a las {local:HH:mm}"
            : $"{prefix} a las {local:HH:mm} · {full}";
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Es) + text[1..];
}
