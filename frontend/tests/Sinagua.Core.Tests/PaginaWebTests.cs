using Sinagua.Core.Comunidad;

namespace Sinagua.Core.Tests;

/// <summary>Página web pública: ubicación pegada de Google Maps, foto y portada sin foto.</summary>
public class PaginaWebTests
{
    [Theory]
    [InlineData("21.1561, -100.9312", 21.1561, -100.9312)]
    [InlineData("21.1561,-100.9312", 21.1561, -100.9312)]
    [InlineData("(21.1561 -100.9312)", 21.1561, -100.9312)]
    [InlineData("https://www.google.com/maps/place/San+Isidro/@21.1561234,-100.9312346,15z/data=!3m1", 21.156123, -100.931235)]
    [InlineData("https://www.google.com/maps/place/X/@21.1,-100.9,15z/data=!3d21.1561!4d-100.9312", 21.1561, -100.9312)]
    [InlineData("https://maps.google.com/?q=21.1561,-100.9312", 21.1561, -100.9312)]
    public void Reads_location_from_coordinates_or_google_maps_links(string text, double lat, double lng)
    {
        Assert.True(PaginaWeb.TryParseUbicacion(text, out var la, out var ln));
        Assert.Equal(lat, la);
        Assert.Equal(lng, ln);
    }

    [Theory]
    [InlineData("San Isidro")]
    [InlineData("95, 10")]
    [InlineData("https://maps.app.goo.gl/abc123")]
    public void Rejects_what_is_not_a_location(string text)
    {
        Assert.False(PaginaWeb.TryParseUbicacion(text, out _, out _));
    }

    [Fact]
    public void Empty_location_means_no_pin()
    {
        Assert.True(PaginaWeb.TryParseUbicacion("  ", out var lat, out var lng));
        Assert.Null(lat);
        Assert.Null(lng);
        Assert.Equal("", PaginaWeb.FormatUbicacion(null, null));
        Assert.Equal("21.1561, -100.9312", PaginaWeb.FormatUbicacion(21.1561, -100.9312));
    }

    [Fact]
    public void Photo_must_be_an_image_up_to_2_mb()
    {
        Assert.Null(PaginaWeb.ValidateFoto("pozo.JPG", 500_000));
        Assert.NotNull(PaginaWeb.ValidateFoto("pozo.pdf", 500_000));
        Assert.NotNull(PaginaWeb.ValidateFoto("pozo.png", 3 * 1024 * 1024));
        Assert.NotNull(PaginaWeb.ValidateFoto("pozo.png", 0));
    }

    [Fact]
    public void Cover_without_photo_uses_initials_and_a_fixed_color()
    {
        Assert.Equal("SI", PaginaWeb.Iniciales("San Isidro"));
        Assert.Equal("CA", PaginaWeb.Iniciales("Comité de Agua del Llano"));
        Assert.Equal("L", PaginaWeb.Iniciales("El Llano"));
        // Mismo tono siempre, sin importar mayúsculas o espacios; igual que la página web.
        Assert.Equal(PaginaWeb.Tono("San Isidro"), PaginaWeb.Tono(" san isidro "));
        Assert.InRange(PaginaWeb.Tono("San Isidro"), 0, 359);
    }
}
