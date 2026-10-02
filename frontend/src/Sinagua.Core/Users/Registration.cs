using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Sinagua.Core.Users;

/// <summary>Datos de registro de una persona (iguales a los que exige la API).</summary>
public record PersonForm(string GivenNames, string PaternalSurname, string? MaternalSurname, string Phone, string Address)
{
    public string FullName => Registration.FullName(GivenNames, PaternalSurname, MaternalSurname);
}

/// <summary>Reglas de registro compartidas por las pantallas; el servidor vuelve a validar.</summary>
public static partial class Registration
{
    public const int PhoneDigits = 10;

    /// <summary>Deja solo dígitos y quita el prefijo +52.</summary>
    public static string NormalizePhone(string phone)
    {
        var digits = NonDigits().Replace(phone, "");
        return digits.Length == 12 && digits.StartsWith("52", StringComparison.Ordinal) ? digits[2..] : digits;
    }

    public static string Clean(string? value) => Spaces().Replace(value ?? "", " ").Trim();

    public static string FullName(string given, string paternal, string? maternal)
        => Clean($"{given} {paternal} {maternal}");

    public static PersonForm Normalize(PersonForm form) => new(
        Clean(form.GivenNames),
        Clean(form.PaternalSurname),
        string.IsNullOrWhiteSpace(form.MaternalSurname) ? null : Clean(form.MaternalSurname),
        NormalizePhone(form.Phone),
        Clean(form.Address));

    /// <summary>Primer error encontrado, o null si los datos están completos.</summary>
    public static string? Validate(PersonForm form)
    {
        if (form.GivenNames.Length == 0)
        {
            return "El nombre es obligatorio.";
        }
        if (form.PaternalSurname.Length == 0)
        {
            return "El apellido paterno es obligatorio.";
        }
        if (form.Phone.Length == 0)
        {
            return "El teléfono es obligatorio.";
        }
        if (form.Phone.Length != PhoneDigits)
        {
            return "El teléfono debe tener 10 dígitos.";
        }
        if (form.Address.Length == 0)
        {
            return "La dirección es obligatoria.";
        }
        if (form.Address.Length < 5)
        {
            return "Escriba una dirección completa.";
        }

        return null;
    }

    public static bool IsEmail(string email) => MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;

    [GeneratedRegex(@"\D+")]
    private static partial Regex NonDigits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
