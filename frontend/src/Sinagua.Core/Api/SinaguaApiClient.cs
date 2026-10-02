using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sinagua.Core.Api;

/// <summary>
/// Cliente HTTP de /api/v1. Lo usan solo la sincronización y el monitor de conexión;
/// las pantallas nunca esperan a la red.
/// </summary>
public class SinaguaApiClient(HttpClient http, ITokenStore tokens) : ISinaguaApi
{
    public bool HasSession => !string.IsNullOrEmpty(tokens.Token);

    public Task<HealthResponse> HealthAsync(CancellationToken ct = default)
        => SendAsync<HealthResponse>(HttpMethod.Get, "health", null, ct);

    public Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
        => SendAsync<LoginResponse>(HttpMethod.Post, "auth/login", request, ct);

    public Task LogoutAsync(CancellationToken ct = default)
        => SendAsync<JsonElement>(HttpMethod.Post, "auth/logout", null, ct);

    public Task<DeviceResponse> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct = default)
        => SendAsync<DeviceResponse>(HttpMethod.Post, "devices", request, ct);

    public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default)
        => SendAsync<PushResponse>(HttpMethod.Post, "sync/push", request, ct);

    public Task<PullResponse> PullAsync(Guid deviceId, long cursor, int limit, CancellationToken ct = default)
        => SendAsync<PullResponse>(HttpMethod.Get, $"sync/pull?device_id={deviceId}&cursor={cursor}&limit={limit}", null, ct);

    public Task<IReadOnlyList<CommunitySummary>> ListCommunitiesAsync(CancellationToken ct = default)
        => SendAsync<IReadOnlyList<CommunitySummary>>(HttpMethod.Get, "admin/communities", null, ct);

    public Task<CommunitySummary> CreateCommunityAsync(CreateCommunityRequest request, CancellationToken ct = default)
        => SendAsync<CommunitySummary>(HttpMethod.Post, "admin/communities", request, ct);

    private static Dictionary<string, string[]>? FieldErrors(JsonElement? details)
    {
        if (details is not { ValueKind: JsonValueKind.Object } obj)
        {
            return null;
        }

        return obj.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.Array
                ? p.Value.EnumerateArray().Select(e => e.GetString() ?? "").ToArray()
                : [p.Value.ToString()]);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (HasSession)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Token);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonDefaults.Options);
        }

        using var response = await http.SendAsync(request, ct);

        if (!response.IsSuccessStatusCode)
        {
            ApiErrorEnvelope? error = null;
            try
            {
                error = await response.Content.ReadFromJsonAsync<ApiErrorEnvelope>(JsonDefaults.Options, ct);
            }
            catch (System.Text.Json.JsonException)
            {
                // Respuesta que no viene de la API (proxy, página de error...).
            }

            throw new ApiException(
                response.StatusCode,
                error?.Error.Code ?? "http_error",
                error?.Error.Message ?? "No se pudo completar la operación en el servidor. Intenta de nuevo en unos minutos.",
                FieldErrors(error?.Error.Details));
        }

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<T>>(JsonDefaults.Options, ct);

        return envelope is null ? throw new ApiException(response.StatusCode, "empty_response", "No se pudo completar la operación en el servidor. Intenta de nuevo en unos minutos.") : envelope.Data;
    }
}
