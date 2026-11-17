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
        Assert.Equal("C", PaginaWeb.Iniciales("La Cañada (prueba)"));
        // Mismo tono siempre, sin importar mayúsculas o espacios; igual que la página web.
        Assert.Equal(PaginaWeb.Tono("San Isidro"), PaginaWeb.Tono(" san isidro "));
        Assert.InRange(PaginaWeb.Tono("San Isidro"), 0, 359);
    }
}

/// <summary>Enlace corto de "Compartir" de Google Maps: se sigue solo hacia Google.</summary>
public class PaginaWebEnlaceCortoTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Uri> Pedidas { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Pedidas.Add(request.RequestUri!);
            return Task.FromResult(responder(request));
        }
    }

    private static HttpResponseMessage Redirige(string a) => new(System.Net.HttpStatusCode.Found) { Headers = { Location = new Uri(a) } };

    [Fact]
    public async Task Follows_the_short_link_to_the_place_and_reads_the_pin()
    {
        var fake = new Fake(r => Redirige("https://www.google.com/maps/place/Atotonilco/@20.98,-100.80,15z/data=!4m6!3m5!8m2!3d20.9812!4d-100.8034"));
        var punto = await PaginaWeb.ResolverEnlaceCortoAsync(new HttpClient(fake), "https://maps.app.goo.gl/abc123");
        Assert.Equal((20.9812, -100.8034), punto);
    }

    [Fact]
    public async Task Reads_the_page_when_the_address_has_no_coordinates()
    {
        var fake = new Fake(r => r.RequestUri!.Host == "maps.app.goo.gl"
            ? Redirige("https://maps.google.com/?q=Atotonilco&ftid=0x1")
            : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("<meta content=\"https://maps.google.com/maps/api/staticmap?center=20.9812%2C-100.8034&amp;zoom=15\">") });
        Assert.Equal((20.9812, -100.8034), await PaginaWeb.ResolverEnlaceCortoAsync(new HttpClient(fake), "https://maps.app.goo.gl/abc123"));
        Assert.Equal(2, fake.Pedidas.Count);
    }

    [Fact]
    public async Task Never_follows_a_link_outside_google()
    {
        var fake = new Fake(r => Redirige("https://sitio-raro.example/@20.98,-100.80"));
        Assert.Null(await PaginaWeb.ResolverEnlaceCortoAsync(new HttpClient(fake), "https://maps.app.goo.gl/abc123"));
        Assert.Null(await PaginaWeb.ResolverEnlaceCortoAsync(new HttpClient(fake), "https://bit.ly/abc"));
        Assert.Single(fake.Pedidas);
    }
}
