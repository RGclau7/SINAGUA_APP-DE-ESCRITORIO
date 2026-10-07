namespace Sinagua.Core.Cobranza;

/// <summary>Cantidades con letra para el recibo: "DOSCIENTOS SETENTA PESOS 00/100 M.N.".</summary>
public static class NumberWords
{
    private static readonly string[] Units =
    [
        "", "UN", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE", "DIEZ",
        "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISÉIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE", "VEINTE",
        "VEINTIÚN", "VEINTIDÓS", "VEINTITRÉS", "VEINTICUATRO", "VEINTICINCO", "VEINTISÉIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE",
    ];

    private static readonly string[] Tens = ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Hundreds = ["", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS"];

    public static string Pesos(long cents)
    {
        var pesos = cents / 100;
        var centavos = cents % 100;
        var words = pesos == 0 ? "CERO" : Words(pesos);
        var unit = pesos == 1 ? "PESO" : (pesos > 0 && pesos % 1_000_000 == 0 ? "DE PESOS" : "PESOS");
        return $"{words} {unit} {centavos:D2}/100 M.N.";
    }

    public static string Words(long n)
    {
        if (n >= 1_000_000)
        {
            var millions = n / 1_000_000;
            var rest = n % 1_000_000;
            var head = millions == 1 ? "UN MILLÓN" : $"{Words(millions)} MILLONES";
            return rest == 0 ? head : $"{head} {Words(rest)}";
        }
        if (n >= 1000)
        {
            var thousands = n / 1000;
            var rest = n % 1000;
            var head = thousands == 1 ? "MIL" : $"{Words(thousands)} MIL";
            return rest == 0 ? head : $"{head} {Words(rest)}";
        }
        if (n >= 100)
        {
            var rest = n % 100;
            if (n == 100)
            {
                return "CIEN";
            }
            return rest == 0 ? Hundreds[n / 100] : $"{Hundreds[n / 100]} {Words(rest)}";
        }
        if (n < 30)
        {
            return Units[n];
        }

        var unit = n % 10;
        return unit == 0 ? Tens[n / 10] : $"{Tens[n / 10]} Y {Units[unit]}";
    }
}
