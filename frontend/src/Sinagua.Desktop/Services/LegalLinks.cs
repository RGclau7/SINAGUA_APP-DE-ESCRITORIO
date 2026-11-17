using System;
using System.Diagnostics;

namespace Sinagua.Desktop.Services;

/// <summary>Direcciones de los avisos de privacidad (páginas públicas del servidor).</summary>
public static class LegalLinks
{
    private static Uri _root = new("http://localhost:8081/");

    /// <summary>Se toma del mismo servidor que la API (http://servidor/api/v1/ → http://servidor/).</summary>
    public static void Configure(string apiBaseUrl)
    {
        if (Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var api) && (api.Scheme == Uri.UriSchemeHttps || api.Scheme == Uri.UriSchemeHttp))
        {
            _root = new Uri(api, "/");
        }
    }

    public static Uri Plataforma => new(_root, "privacidad");

    public static Uri Acuerdo => new(_root, "acuerdo-comite");

    public static Uri Comunidad(Guid communityId) => new(_root, $"privacidad/comunidad/{communityId}");

    /// <summary>Abre la página en el navegador. Solo direcciones http(s) armadas aquí, nunca texto del usuario.</summary>
    public static void Open(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Sin navegador: no se puede abrir; la persona puede escribir la dirección.
        }
    }
}
