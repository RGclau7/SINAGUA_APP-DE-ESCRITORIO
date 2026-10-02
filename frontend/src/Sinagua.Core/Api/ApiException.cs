using System.Net;

namespace Sinagua.Core.Api;

/// <summary>Error devuelto por la API con su código estable (ej. "validation_error").</summary>
public class ApiException(HttpStatusCode status, string code, string message,
    IReadOnlyDictionary<string, string[]>? fieldErrors = null) : Exception(message)
{
    /// <summary>Errores por campo de un validation_error (ej. "admin.phone" → ["El teléfono debe tener 10 dígitos."]).</summary>
    public IReadOnlyDictionary<string, string[]> FieldErrors { get; } = fieldErrors ?? new Dictionary<string, string[]>();

    /// <summary>El mensaje y, si los hay, los errores de cada campo, para mostrarlos en pantalla.</summary>
    public string Describe() => FieldErrors.Count == 0
        ? Message
        : string.Join(" ", FieldErrors.Values.SelectMany(v => v).Distinct());

    public HttpStatusCode Status { get; } = status;

    public string Code { get; } = code;
}
