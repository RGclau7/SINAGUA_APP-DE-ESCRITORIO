using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Platform;
using SkiaSharp;

namespace Sinagua.Desktop.Services;

/// <summary>Una tabla del reporte. Widths son proporciones; Right indica columnas de importes.</summary>
public record PdfTable(string? Title, string[] Headers, float[] Widths, bool[] Right, IReadOnlyList<string[]> Rows, string[]? Total = null);

/// <summary>Reporte o corte: título, datos en resumen, tablas y, si se piden, líneas de firma.</summary>
public record PdfReport(string Title, string? Subtitle, IReadOnlyList<(string Label, string Value)> Summary, IReadOnlyList<PdfTable> Tables,
    IReadOnlyList<string>? Signatures = null, string? Community = null, string? Note = null, IReadOnlyList<PdfChart>? Charts = null);

/// <summary>Una serie de una gráfica: nombre (para la leyenda), valores y color (0xRRGGBB).</summary>
public record PdfSeries(string Name, IReadOnlyList<long> Values, uint Color);

/// <summary>
/// Gráfica de barras para el PDF: verticales agrupadas (una por serie en cada etiqueta, por ejemplo
/// meses) u horizontales (una barra por etiqueta, con su valor al lado). Format escribe los valores.
/// </summary>
public record PdfChart(string Title, IReadOnlyList<string> Labels, IReadOnlyList<PdfSeries> Series, bool Horizontal = false,
    Func<long, string>? Format = null);

/// <summary>
/// Reportes y cortes en PDF tamaño carta, hechos en el equipo con SkiaSharp y la letra Inter (como
/// el recibo), sin conexión. Las tablas largas siguen en hojas nuevas con su encabezado.
/// </summary>
public static class ReportPdf
{
    private const float Width = 612;
    private const float Height = 792;
    private const float Margin = 40;
    private static readonly SKColor Accent = new(0x0B, 0x6F, 0xA4);
    private static readonly SKColor Muted = new(0x5A, 0x6A, 0x7E);
    private static readonly SKColor Band = new(0xEE, 0xF2, 0xF6);

    public static byte[] Create(PdfReport report)
    {
        using var regular = Typeface("Inter-Regular.ttf", SKFontStyle.Normal);
        using var bold = Typeface("Inter-Bold.ttf", SKFontStyle.Bold);
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = report.Title, Creator = "SINAGUA", Producer = "SINAGUA" }))
        {
            var page = new Page(document, report, regular, bold);
            var y = page.Start();

            foreach (var (label, value) in report.Summary)
            {
                y = page.Need(y, 16);
                Text(page.Canvas, label, Margin, y, 10, regular, Muted);
                TextRight(page.Canvas, value, Width - Margin, y, 11, bold, SKColors.Black);
                y += 16;
            }
            if (report.Summary.Count > 0)
            {
                y += 8;
            }

            foreach (var chart in report.Charts ?? [])
            {
                y = DrawChart(page, chart, y, regular, bold);
                y += 16;
            }

            foreach (var table in report.Tables)
            {
                y = DrawTable(page, table, y, regular, bold);
                y += 14;
            }

            if (report.Note is { } note)
            {
                y = page.Need(y, 30);
                Text(page.Canvas, note, Margin, y, 9, regular, Muted, Width - 2 * Margin);
                y += 20;
            }

            if (report.Signatures is { Count: > 0 } signatures)
            {
                y = page.Need(y, 80) + 50;
                var slot = (Width - 2 * Margin) / signatures.Count;
                using var pen = new SKPaint { Color = Muted, StrokeWidth = 0.6f, IsAntialias = true };
                for (var i = 0; i < signatures.Count; i++)
                {
                    var x = Margin + i * slot;
                    page.Canvas.DrawLine(x + 10, y, x + slot - 10, y, pen);
                    Text(page.Canvas, signatures[i], x + 10, y + 13, 9, regular, Muted, slot - 20);
                }
            }

            page.End();
            document.Close();
        }

        return stream.ToArray();
    }

    /// <summary>Guarda el PDF en una carpeta temporal y lo abre en el visor del equipo (de ahí se imprime).</summary>
    public static string OpenTemp(PdfReport report, string fileName)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SINAGUA");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);
        File.WriteAllBytes(path, Create(report));
        FileOpener.Open(path);
        return path;
    }

    private static float DrawTable(Page page, PdfTable table, float y, SKTypeface regular, SKTypeface bold)
    {
        var total = table.Widths.Sum();
        var usable = Width - 2 * Margin;
        var xs = new float[table.Widths.Length + 1];
        xs[0] = Margin;
        for (var i = 0; i < table.Widths.Length; i++)
        {
            xs[i + 1] = xs[i] + usable * table.Widths[i] / total;
        }

        float Header(float top)
        {
            if (table.Title is { } title)
            {
                Text(page.Canvas, title, Margin, top, 12, bold, Accent);
                top += 16;
            }
            using (var fill = new SKPaint { Color = Band })
            {
                page.Canvas.DrawRect(Margin, top - 11, usable, 16, fill);
            }
            Row(page.Canvas, table.Headers, top, 8, bold, Muted);
            return top + 17;
        }

        void Row(SKCanvas canvas, string[] cells, float at, float size, SKTypeface face, SKColor color)
        {
            for (var i = 0; i < cells.Length && i < table.Widths.Length; i++)
            {
                if (table.Right.ElementAtOrDefault(i))
                {
                    TextRight(canvas, cells[i], xs[i + 1] - 4, at, size, face, color);
                }
                else
                {
                    Text(canvas, cells[i], xs[i] + 4, at, size, face, color, xs[i + 1] - xs[i] - 8);
                }
            }
        }

        y = page.Need(y, 50);
        y = Header(y);
        if (table.Rows.Count == 0)
        {
            Text(page.Canvas, "Sin movimientos.", Margin + 4, y, 9, regular, Muted);
            y += 15;
        }
        foreach (var cells in table.Rows)
        {
            var before = page.Number;
            y = page.Need(y, 15);
            if (page.Number != before)
            {
                y = Header(y);
            }
            Row(page.Canvas, cells, y, 9, regular, SKColors.Black);
            y += 15;
        }
        if (table.Total is { } totals)
        {
            y = page.Need(y, 20);
            using (var pen = new SKPaint { Color = new SKColor(0xE1, 0xE7, 0xEE), StrokeWidth = 1 })
            {
                page.Canvas.DrawLine(Margin, y - 10, Width - Margin, y - 10, pen);
            }
            Row(page.Canvas, totals, y + 2, 10, bold, SKColors.Black);
            y += 18;
        }
        return y;
    }

    private static float DrawChart(Page page, PdfChart chart, float y, SKTypeface regular, SKTypeface bold)
    {
        var format = chart.Format ?? (v => v.ToString(CultureInfo.InvariantCulture));
        var usable = Width - 2 * Margin;
        var max = Math.Max(1, chart.Series.SelectMany(s => s.Values).DefaultIfEmpty(0).Max());
        static SKColor Color(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        if (chart.Horizontal)
        {
            const float rowHeight = 16;
            var series = chart.Series[0];
            y = page.Need(y, 24 + Math.Min(chart.Labels.Count, 4) * rowHeight);
            Text(page.Canvas, chart.Title, Margin, y, 12, bold, Accent);
            y += 16;
            const float labelWidth = 170;
            const float valueWidth = 90;
            var barMax = usable - labelWidth - valueWidth;
            using var fill = new SKPaint { Color = Color(series.Color), IsAntialias = true };
            using var track = new SKPaint { Color = Band, IsAntialias = true };
            for (var i = 0; i < chart.Labels.Count; i++)
            {
                y = page.Need(y, rowHeight);
                var value = series.Values.ElementAtOrDefault(i);
                Text(page.Canvas, chart.Labels[i], Margin, y, 9, regular, SKColors.Black, labelWidth - 8);
                var x = Margin + labelWidth;
                page.Canvas.DrawRoundRect(new SKRect(x, y - 8, x + barMax, y + 1), 3, 3, track);
                var w = (float)(barMax * Math.Max(0, value) / max);
                if (w > 0)
                {
                    page.Canvas.DrawRoundRect(new SKRect(x, y - 8, x + Math.Max(w, 3), y + 1), 3, 3, fill);
                }
                TextRight(page.Canvas, format(value), Width - Margin, y, 9, bold, value < 0 ? new SKColor(0xB4, 0x23, 0x18) : SKColors.Black);
                y += rowHeight;
            }
            return y;
        }

        const float plot = 120;
        y = page.Need(y, plot + 60);
        Text(page.Canvas, chart.Title, Margin, y, 12, bold, Accent);

        // Leyenda a la derecha del título.
        var lx = Width - Margin;
        using (var font = new SKFont(regular, 8))
        {
            foreach (var s in chart.Series.Reverse())
            {
                var w = Measure(font, s.Name);
                lx -= w;
                Text(page.Canvas, s.Name, lx, y, 8, regular, Muted);
                lx -= 12;
                using var swatch = new SKPaint { Color = Color(s.Color) };
                page.Canvas.DrawRect(lx, y - 7, 8, 8, swatch);
                lx -= 10;
            }
        }
        y += 12;

        var bottom = y + plot;
        const float axis = 60;
        var left = Margin + axis;
        var width = Width - Margin - left;
        using (var grid = new SKPaint { Color = new SKColor(0xE1, 0xE7, 0xEE), StrokeWidth = 0.6f })
        {
            for (var g = 0; g <= 4; g++)
            {
                var gy = bottom - plot * g / 4;
                page.Canvas.DrawLine(left, gy, Width - Margin, gy, grid);
                TextRight(page.Canvas, format(max * g / 4), left - 6, gy + 3, 7, regular, Muted);
            }
        }

        var groups = Math.Max(1, chart.Labels.Count);
        var slot = width / groups;
        var bar = Math.Min(18, (slot * 0.7f) / Math.Max(1, chart.Series.Count));
        for (var i = 0; i < chart.Labels.Count; i++)
        {
            var groupWidth = bar * chart.Series.Count + 2 * (chart.Series.Count - 1);
            var x = left + slot * i + (slot - groupWidth) / 2;
            foreach (var s in chart.Series)
            {
                var value = Math.Max(0, s.Values.ElementAtOrDefault(i));
                var h = (float)(plot * value / max);
                using var fill = new SKPaint { Color = Color(s.Color), IsAntialias = true };
                if (h > 0)
                {
                    page.Canvas.DrawRect(x, bottom - Math.Max(h, 1), bar, Math.Max(h, 1), fill);
                }
                x += bar + 2;
            }
            using var font = new SKFont(regular, 8);
            var label = Fit(chart.Labels[i], font, slot - 2);
            Text(page.Canvas, label, left + slot * i + (slot - Measure(font, label)) / 2, bottom + 11, 8, regular, Muted);
        }
        return bottom + 22;
    }

    private sealed class Page(SKDocument document, PdfReport report, SKTypeface regular, SKTypeface bold)
    {
        public SKCanvas Canvas { get; private set; } = null!;

        public int Number { get; private set; }

        public float Start()
        {
            Number++;
            Canvas = document.BeginPage(Width, Height);
            using (var band = new SKPaint { Color = Accent })
            {
                Canvas.DrawRect(0, 0, Width, 6, band);
            }
            Text(Canvas, "SINAGUA", Margin, Margin + 6, 16, bold, Accent);
            Text(Canvas, report.Community is null ? "Comité del pozo comunitario" : $"Comité del pozo · {report.Community}", Margin, Margin + 22, 9, regular, Muted);
            TextRight(Canvas, report.Title, Width - Margin, Margin + 6, 14, bold, SKColors.Black);
            if (report.Subtitle is { } subtitle)
            {
                TextRight(Canvas, subtitle, Width - Margin, Margin + 22, 9, regular, Muted);
            }
            var printed = $"Impreso el {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} · hoja {Number}";
            Text(Canvas, printed, Margin, Height - Margin + 16, 8, regular, Muted);
            return Margin + 54;
        }

        /// <summary>Si no cabe lo que sigue, pasa a una hoja nueva.</summary>
        public float Need(float y, float height)
        {
            if (y + height <= Height - Margin)
            {
                return y;
            }

            document.EndPage();
            return Start();
        }

        public void End() => document.EndPage();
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
