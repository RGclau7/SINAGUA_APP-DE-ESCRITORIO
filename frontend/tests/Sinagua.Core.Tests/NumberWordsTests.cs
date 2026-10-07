using Sinagua.Core.Cobranza;

namespace Sinagua.Core.Tests;

public class NumberWordsTests
{
    [Theory]
    [InlineData(27000, "DOSCIENTOS SETENTA PESOS 00/100 M.N.")]
    [InlineData(15050, "CIENTO CINCUENTA PESOS 50/100 M.N.")]
    [InlineData(100, "UN PESO 00/100 M.N.")]
    [InlineData(10000, "CIEN PESOS 00/100 M.N.")]
    [InlineData(2100, "VEINTIÚN PESOS 00/100 M.N.")]
    [InlineData(4500, "CUARENTA Y CINCO PESOS 00/100 M.N.")]
    [InlineData(150000, "MIL QUINIENTOS PESOS 00/100 M.N.")]
    [InlineData(1234500, "DOCE MIL TRESCIENTOS CUARENTA Y CINCO PESOS 00/100 M.N.")]
    [InlineData(100000000, "UN MILLÓN DE PESOS 00/100 M.N.")]
    [InlineData(99, "CERO PESOS 99/100 M.N.")]
    public void Amount_in_words(long cents, string words) => Assert.Equal(words, NumberWords.Pesos(cents));
}
