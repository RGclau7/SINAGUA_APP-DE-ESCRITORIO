using System.Net;

namespace Sinagua.Core.Api;

/// <summary>Error devuelto por la API con su código estable (ej. "validation_error").</summary>
public class ApiException(HttpStatusCode status, string code, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;

    public string Code { get; } = code;
}
