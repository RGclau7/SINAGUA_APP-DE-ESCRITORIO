using System;
using System.IO;
using Sinagua.Desktop.Services;
using SkiaSharp;
using Xunit;

namespace Sinagua.Desktop.Tests;

/// <summary>Las fotos pesadas se reducen antes de subirlas; las ligeras y los PDF no se tocan.</summary>
public class PhotoShrinkerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sinagua-shrink-" + Guid.NewGuid().ToString("N"));

    public PhotoShrinkerTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>Foto de ruido (no se comprime bien) para que pese varios MB, como una de teléfono.</summary>
    private string NoisyPhoto(int width, int height, string name)
    {
        using var bitmap = new SKBitmap(width, height);
        var random = new Random(7);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
            }
        }

        var path = Path.Combine(_folder, name);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void Heavy_photo_becomes_a_light_jpg_of_at_most_1600_px()
    {
        var original = NoisyPhoto(3000, 2000, "telefono.png");
        Assert.True(new FileInfo(original).Length > 5 * 1024 * 1024);

        var shrunk = PhotoShrinker.Shrink(original, _folder);

        Assert.NotEqual(original, shrunk);
        Assert.Equal(".jpg", Path.GetExtension(shrunk));
        Assert.True(new FileInfo(shrunk).Length < 5 * 1024 * 1024);
        using var codec = SKCodec.Create(shrunk);
        Assert.Equal(1600, codec.Info.Width);
        Assert.Equal(1067, codec.Info.Height);
        Assert.True(File.Exists(original));
    }

    [Fact]
    public void Light_photo_and_pdf_are_kept_as_they_are()
    {
        var small = NoisyPhoto(200, 150, "chica.png");
        Assert.Equal(small, PhotoShrinker.Shrink(small, _folder));

        var pdf = Path.Combine(_folder, "recibo.pdf");
        File.WriteAllText(pdf, "%PDF-1.4");
        Assert.Equal(pdf, PhotoShrinker.Shrink(pdf, _folder));
    }
}
