using System.Text;
using Avalonia.Headless.XUnit;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Padron;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.Tests;

public class ReciboPdfTests
{
    private static Recibo Sample(int lines = 2, bool voided = false) => new(
        Guid.NewGuid(), "E01-000123", new DateTimeOffset(2026, 10, 6, 19, 27, 0, TimeSpan.Zero), "Torres", "Camino al Salto 21, La Loma", "Ramón Torres",
        "José Martínez", Enumerable.Range(0, lines).Select(i => new ReciboLine($"Cuota de mes {i + 1}", 15000)).ToList(), lines * 15000L,
        voided, voided ? "Se cobró a la familia equivocada" : null, RowState.Synced, null);

    [AvaloniaFact]
    public void Creates_a_pdf_receipt()
    {
        var pdf = ReciboPdf.Create(Sample(), "San Isidro");

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal("Recibo E01-000123.pdf", ReciboPdf.FileName(Sample()));
        SaveForReview("recibo", pdf);
    }

    [AvaloniaFact]
    public void Long_receipts_and_voided_ones_still_render()
    {
        var pdf = ReciboPdf.Create(Sample(lines: 30, voided: true), null);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        // Varias hojas.
        Assert.True(CountOccurrences(Encoding.ASCII.GetString(pdf), "/Type /Page\n") + CountOccurrences(Encoding.ASCII.GetString(pdf), "/Type /Page ") >= 2
            || Encoding.ASCII.GetString(pdf).Contains("/Count 2") || Encoding.ASCII.GetString(pdf).Contains("/Count 3"));
        SaveForReview("recibo-anulado", pdf);
    }

    [AvaloniaFact]
    public void Report_with_long_tables_and_signatures_renders()
    {
        var rows = Enumerable.Range(1, 90).Select(i => new[] { $"E01-{i:000000}", "08/10/2026", $"Titular {i}", "$150.00" }).ToList();
        var pdf = ReportPdf.Create(new PdfReport("Corte de cobranza", "José · 08/10/2026", [("Total a entregar", "$13,500.00")],
            [new PdfTable("Recibos", ["FOLIO", "FECHA", "TITULAR", "IMPORTE"], [1, 1, 3, 1], [false, false, false, true], rows, ["", "", "Total", "$13,500.00"])],
            ["Entrega", "Recibe"], "San Isidro"));

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        SaveForReview("corte", pdf);
    }

    private static int CountOccurrences(string text, string value) => (text.Length - text.Replace(value, "").Length) / Math.Max(1, value.Length);

    private static void SaveForReview(string name, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".pdf"), pdf);
        }
    }
}
