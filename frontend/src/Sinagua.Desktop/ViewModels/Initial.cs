using System;
using System.Linq;

namespace Sinagua.Desktop.ViewModels;

public static class Initial
{
    /// <summary>Iniciales para el avatar: "Lupita Hernández" → "LH".</summary>
    public static string Of(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => char.IsLetter(p[0]))
            .ToArray();

        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[^1][..1]).ToUpperInvariant(),
        };
    }
}
