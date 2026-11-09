using System;
using System.Globalization;
using System.IO;
using Avalonia.Platform;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Padron;
using SkiaSharp;

namespace Sinagua.Desktop.Services;

/// <summary>
/// Recibo de pago en PDF (media carta), hecho con el motor de dibujo que ya usa la app, sin
/// conexión ni programas extra. Lleva la comunidad, el folio, la familia, lo pagado, el total con
/// letra y quién cobró; si el recibo está anulado lo dice en grande.
/// </summary>
public static class ReciboPdf
{
    // Media carta horizontal en puntos (1/72 de pulgada): 8.5 x 5.5 in.
    private const float Width = 612;
    private const float Height = 396;
    private const float Margin = 36;

    public static byte[] Create(Recibo recibo, string? community)
    {
        using var regular = Typeface("Inter-Regular.ttf", SKFontStyle.Normal);
        using var bold = Typeface("Inter-Bold.ttf", SKFontStyle.Bold);
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
               {
                   Title = $"Recibo {recibo.Folio}",
                   Creator = "SINAGUA",
                   Producer = "SINAGUA",
               }))
        {
            // Una hoja; si hay muchos conceptos, se agregan las que hagan falta.
            var lines = recibo.Lines;
            var index = 0;
            var page = 1;
            do
            {
                var canvas = document.BeginPage(Width, Height);
                var y = Header(canvas, recibo, community, regular, bold, page);
                var bottom = Height - Margin - 92;
                while (index < lines.Count && y < bottom)
                {
                    Text(canvas, lines[index].Concept, Margin + 4, y, 10, regular, SKColors.Black, maxWidth: Width - 2 * Margin - 110);
                    TextRight(canvas, PadronDirectory.Money(lines[index].AmountCents), Width - Margin - 4, y, 10, regular, SKColors.Black);
                    y += 16;
                    index++;
                }

                if (index >= lines.Count)
                {
                    Footer(canvas, recibo, regular, bold, y);
                }
                if (recibo.IsVoided)
                {
                    Voided(canvas, bold, recibo.VoidReason);
                }

                document.EndPage();
                page++;
            }
            while (index < lines.Count);

            document.Close();
        }

        return stream.ToArray();
    }

    /// <summary>Nombre de archivo sugerido: "Recibo E01-000001.pdf".</summary>
    public static string FileName(Recibo recibo) => $"Recibo {recibo.Folio}.pdf";

    private static float Header(SKCanvas canvas, Recibo recibo, string? community, SKTypeface regular, SKTypeface bold, int page)
    {
        var accent = new SKColor(0x0B, 0x6F, 0xA4);
        var muted = new SKColor(0x5A, 0x6A, 0x7E);

        using (var band = new SKPaint { Color = accent })
        {
            canvas.DrawRect(0, 0, Width, 6, band);
        }

        Text(canvas, "SINAGUA", Margin, Margin + 8, 16, bold, accent);
        Text(canvas, community is null ? "Comité del pozo comunitario" : $"Comité del pozo · {community}", Margin, Margin + 24, 9, regular, muted);

        TextRight(canvas, "RECIBO DE PAGO", Width - Margin, Margin + 4, 9, bold, muted);
        TextRight(canvas, recibo.Folio, Width - Margin, Margin + 24, 18, bold, SKColors.Black);
        TextRight(canvas, recibo.PaidAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + (page > 1 ? $" · hoja {page}" : ""),
            Width - Margin, Margin + 38, 9, regular, muted);

        var y = Margin + 58f;
        Line(canvas, y);
        y += 18;
        Text(canvas, "Titular", Margin, y, 8, regular, muted);
        Text(canvas, "Domicilio", Margin + 220, y, 8, regular, muted);
        y += 13;
        Text(canvas, recibo.Titular ?? recibo.Familia, Margin, y, 11, bold, SKColors.Black, maxWidth: 210);
        Text(canvas, recibo.Domicilio, Margin + 220, y, 11, regular, SKColors.Black, maxWidth: Width - 2 * Margin - 220);
        y += 13;
        if (recibo.Paquete is { } paquete)
        {
            Text(canvas, paquete, Margin + 220, y, 8, regular, muted, maxWidth: Width - 2 * Margin - 220);
            y += 11;
        }

        y += 16;
        using (var fill = new SKPaint { Color = new SKColor(0xEE, 0xF2, 0xF6) })
        {
            canvas.DrawRect(Margin, y - 11, Width - 2 * Margin, 16, fill);
        }
        Text(canvas, "CONCEPTO", Margin + 4, y, 8, bold, muted);
        TextRight(canvas, "IMPORTE", Width - Margin - 4, y, 8, bold, muted);
        return y + 18;
    }

    private static void Footer(SKCanvas canvas, Recibo recibo, SKTypeface regular, SKTypeface bold, float y)
    {
        var muted = new SKColor(0x5A, 0x6A, 0x7E);
        y += 2;
        Line(canvas, y - 10);
        Text(canvas, "Total pagado", Margin + 4, y + 6, 11, bold, SKColors.Black);
        TextRight(canvas, PadronDirectory.Money(recibo.TotalCents), Width - Margin - 4, y + 8, 15, bold, SKColors.Black);
        Text(canvas, $"({NumberWords.Pesos(recibo.TotalCents)})", Margin + 4, y + 22, 8, regular, muted, maxWidth: Width - 2 * Margin);

        var sign = Height - Margin - 6;
        using (var pen = new SKPaint { Color = muted, StrokeWidth = 0.6f, IsAntialias = true })
        {
            canvas.DrawLine(Width - Margin - 190, sign - 12, Width - Margin, sign - 12, pen);
        }
        TextRight(canvas, "Firma de quien recibe", Width - Margin, sign, 8, regular, muted);
        if (recibo.Cobradores is { Length: > 0 } cobradores)
        {
            Text(canvas, $"Cobradores: {cobradores}", Margin, sign - 12, 8, regular, muted, maxWidth: Width - 2 * Margin - 210);
        }
        Text(canvas, "Conserve este recibo. Cada mes y multa se paga completo.", Margin, sign, 8, regular, muted);
    }

    private static void Voided(SKCanvas canvas, SKTypeface bold, string? reason)
    {
        canvas.Save();
        canvas.RotateDegrees(-18, Width / 2, Height / 2);
        using var font = new SKFont(bold, 64);
        using var paint = new SKPaint { Color = new SKColor(0xB3, 0x26, 0x1E, 0x55), IsAntialias = true };
        var text = "ANULADO";
        canvas.DrawText(text, Width / 2 - Measure(font, text) / 2, Height / 2 + 20, font, paint);
        canvas.Restore();
        if (reason is not null)
        {
            Text(canvas, $"Recibo anulado. Motivo: {reason}", Margin, Height - Margin - 22, 9, bold, new SKColor(0xB3, 0x26, 0x1E), maxWidth: Width - 2 * Margin);
        }
    }

    private static void Line(SKCanvas canvas, float y)
    {
        using var pen = new SKPaint { Color = new SKColor(0xE1, 0xE7, 0xEE), StrokeWidth = 1 };
        canvas.DrawLine(Margin, y, Width - Margin, y, pen);
    }

    private static void Text(SKCanvas canvas, string text, float x, float y, float size, SKTypeface face, SKColor color, float? maxWidth = null)
    {
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        if (maxWidth is { } max)
        {
            text = Fit(text, font, max);
        }
        canvas.DrawText(text, x, y, font, paint);
    }

    private static void TextRight(SKCanvas canvas, string text, float right, float y, float size, SKTypeface face, SKColor color)
    {
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, right - Measure(font, text), y, font, paint);
    }

    private static float Measure(SKFont font, string text)
    {
        using var paint = new SKPaint(font);
        return paint.MeasureText(text);
    }

    /// <summary>Recorta con "…" lo que no cabe en el ancho.</summary>
    private static string Fit(string text, SKFont font, float max)
    {
        if (Measure(font, text) <= max)
        {
            return text;
        }

        while (text.Length > 1 && Measure(font, text + "…") > max)
        {
            text = text[..^1];
        }
        return text.TrimEnd() + "…";
    }

    /// <summary>La misma letra Inter de la app (viene en el paquete Avalonia.Fonts.Inter).</summary>
    private static SKTypeface Typeface(string file, SKFontStyle fallback)
    {
        try
        {
            using var asset = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{file}"));
            using var copy = new MemoryStream();
            asset.CopyTo(copy);
            copy.Position = 0;
            return SKTypeface.FromStream(copy) ?? SKTypeface.FromFamilyName(null, fallback);
        }
        catch (Exception)
        {
            return SKTypeface.FromFamilyName(null, fallback);
        }
    }
}
