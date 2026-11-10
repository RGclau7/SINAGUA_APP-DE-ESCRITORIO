using System;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Sinagua.Desktop.Services;

/// <summary>
/// Antes de guardar o subir una foto (activación de cuenta, comprobantes de gasto) la reduce a un
/// tamaño que el servidor siempre acepta: lado mayor de 1600 px y JPG de calidad 80 (unos
/// cientos de KB). Las fotos de teléfono pesan 3–8 MB y fallaban al subir. Los PDF y las fotos ya
/// ligeras se dejan igual. Si algo falla al convertir, se usa el archivo original.
/// </summary>
public static class PhotoShrinker
{
    public const int MaxSide = 1600;
    public const int Quality = 80;

    /// <summary>Fotos de hasta este peso y tamaño no se tocan.</summary>
    public const long KeepBelowBytes = 1024 * 1024;

    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png"];

    /// <summary>Devuelve la ruta de la foto lista para subir (una copia reducida o la misma).</summary>
    public static string Shrink(string path, string? outputFolder = null)
    {
        if (!ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) || !File.Exists(path))
        {
            return path;
        }

        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null)
            {
                return path;
            }

            var info = codec.Info;
            var longest = Math.Max(info.Width, info.Height);
            if (new FileInfo(path).Length <= KeepBelowBytes && longest <= MaxSide)
            {
                return path;
            }

            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null)
            {
                return path;
            }

            var scale = Math.Min(1.0, (double)MaxSide / longest);
            var width = Math.Max(1, (int)Math.Round(info.Width * scale));
            var height = Math.Max(1, (int)Math.Round(info.Height * scale));
            using var resized = decoded.Resize(new SKImageInfo(width, height), SKFilterQuality.High) ?? decoded.Copy();
            using var oriented = ApplyOrientation(resized, codec.EncodedOrigin);
            using var image = SKImage.FromBitmap(oriented);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, Quality);
            if (data is null)
            {
                return path;
            }

            var folder = outputFolder ?? Path.Combine(Path.GetTempPath(), "sinagua-fotos");
            Directory.CreateDirectory(folder);
            var output = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "-" + Guid.NewGuid().ToString("N")[..8] + ".jpg");
            using (var stream = File.Create(output))
            {
                data.SaveTo(stream);
            }

            return output;
        }
        catch (Exception)
        {
            return path;
        }
    }

    /// <summary>Gira la foto como la tomó el teléfono (la orientación EXIF se pierde al convertir).</summary>
    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        var degrees = origin switch
        {
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0,
        };
        if (degrees == 0)
        {
            return source.Copy();
        }

        var swap = degrees != 180;
        var rotated = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        using var canvas = new SKCanvas(rotated);
        canvas.Translate(rotated.Width / 2f, rotated.Height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return rotated;
    }
}
