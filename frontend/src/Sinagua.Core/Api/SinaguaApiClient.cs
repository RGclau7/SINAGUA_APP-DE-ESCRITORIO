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

    public Task<LegalAcceptResponse> AcceptLegalAsync(LegalAcceptRequest request, CancellationToken ct = default)
        => SendAsync<LegalAcceptResponse>(HttpMethod.Post, "legal/aceptar", request, ct);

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

    public Task<IReadOnlyList<CommunityUser>> ListCommunityUsersAsync(Guid communityId, CancellationToken ct = default)
        => SendAsync<IReadOnlyList<CommunityUser>>(HttpMethod.Get, $"admin/communities/{communityId}/users", null, ct);

    public Task<CommunityDetail> GetCommunityAsync(Guid communityId, CancellationToken ct = default)
        => SendAsync<CommunityDetail>(HttpMethod.Get, $"admin/communities/{communityId}", null, ct);

    public Task<CommunityStats> GetCommunityStatsAsync(Guid communityId, int meses, CancellationToken ct = default)
        => SendAsync<CommunityStats>(HttpMethod.Get, $"admin/communities/{communityId}/estadisticas?meses={meses}", null, ct);

    public Task<IReadOnlyList<CommunityComparison>> CompareCommunitiesAsync(int meses, CancellationToken ct = default)
        => SendAsync<IReadOnlyList<CommunityComparison>>(HttpMethod.Get, $"admin/estadisticas?meses={meses}", null, ct);

    public Task<ChangeAdminResponse> ChangeCommunityAdminAsync(Guid communityId, ChangeAdminRequest request, CancellationToken ct = default)
        => SendAsync<ChangeAdminResponse>(HttpMethod.Post, $"admin/communities/{communityId}/admin", request, ct);

    public Task<CommunitySummary> SetCommunityActiveAsync(Guid communityId, bool active, SetCommunityActiveRequest request, CancellationToken ct = default)
        => SendAsync<CommunitySummary>(HttpMethod.Post, $"admin/communities/{communityId}/{(active ? "activate" : "deactivate")}", request, ct);

    public Task<IReadOnlyList<SuperAdminInfo>> GetSuperAdminsAsync(CancellationToken ct = default)
        => SendAsync<IReadOnlyList<SuperAdminInfo>>(HttpMethod.Get, "admin/superadmins", null, ct);

    public Task<SuperAdminInfo> InviteSuperAdminAsync(InviteSuperAdminRequest request, CancellationToken ct = default)
        => SendAsync<SuperAdminInfo>(HttpMethod.Post, "admin/superadmins", request, ct);

    public Task<SuperAdminInfo> UpdateSuperAdminAsync(Guid id, UpdateSuperAdminRequest request, CancellationToken ct = default)
        => SendAsync<SuperAdminInfo>(HttpMethod.Patch, $"admin/superadmins/{id}", request, ct);

    public Task<IReadOnlyList<SuperBitacoraEntry>> GetSuperBitacoraAsync(int page, Guid? userId = null, CancellationToken ct = default)
        => SendAsync<IReadOnlyList<SuperBitacoraEntry>>(HttpMethod.Get, $"admin/bitacora?page={page}" + (userId is { } id ? $"&user_id={id}" : ""), null, ct);

    public Task<SecurityPinStatus> GetSecurityPinStatusAsync(CancellationToken ct = default)
        => SendAsync<SecurityPinStatus>(HttpMethod.Get, "admin/security-pin", null, ct);

    public Task<SecurityPinStatus> SetSecurityPinAsync(SetSecurityPinRequest request, CancellationToken ct = default)
        => SendAsync<SecurityPinStatus>(HttpMethod.Put, "admin/security-pin", request, ct);

    public Task<InviteResponse> InviteAsync(Guid communityId, InviteRequest request, CancellationToken ct = default)
        => SendAsync<InviteResponse>(HttpMethod.Post, $"admin/communities/{communityId}/invitations", request, ct);

    public async Task<ActivateAccountResponse> ActivateAccountAsync(ActivateAccountRequest request, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(request.PhotoPath);
        using var file = new StreamContent(stream);
        var ext = Path.GetExtension(request.PhotoPath).ToLowerInvariant();
        file.Headers.ContentType = new MediaTypeHeaderValue(ext == ".png" ? "image/png" : "image/jpeg");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(request.Email), "email" },
            { new StringContent(request.Pin), "pin" },
            { new StringContent(request.Password), "password" },
            { new StringContent(request.PasswordConfirmation), "password_confirmation" },
            { file, "photo", Path.GetFileName(request.PhotoPath) },
        };
        if (request.DeviceId is { } deviceId)
        {
            form.Add(new StringContent(deviceId.ToString()), "device_id");
        }
        using var message = new HttpRequestMessage(HttpMethod.Post, "activation") { Content = form };
        using var response = await SendRawAsync(message, ct, withFieldErrors: true);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<ActivateAccountResponse>>(JsonDefaults.Options, ct);
        return envelope?.Data ?? throw new ApiException(response.StatusCode, "empty_response", "No se pudo completar la operación en el servidor. Intenta de nuevo en unos minutos.");
    }

    public Task<AutorizacionesResponse> GetAutorizacionesAsync(CancellationToken ct = default)
        => SendAsync<AutorizacionesResponse>(HttpMethod.Get, "autorizaciones", null, ct);

    public Task<AutorizacionInfo> CreateAutorizacionAsync(CreateAutorizacionRequest request, CancellationToken ct = default)
        => SendAsync<AutorizacionInfo>(HttpMethod.Post, "autorizaciones", request, ct);

    public Task<AutorizacionInfo> RedeemAutorizacionAsync(RedeemAutorizacionRequest request, CancellationToken ct = default)
        => SendAsync<AutorizacionInfo>(HttpMethod.Post, "autorizaciones/canjear", request, ct);

    public Task<PaginaWebInfo> GetPaginaWebAsync(CancellationToken ct = default)
        => SendAsync<PaginaWebInfo>(HttpMethod.Get, "ajustes", null, ct);

    public Task<PaginaWebInfo> UpdatePaginaWebAsync(PaginaWebUpdate request, CancellationToken ct = default)
        => SendAsync<PaginaWebInfo>(HttpMethod.Patch, "ajustes", request, ct);

    public Task<PaginaWebInfo> DeleteFotoComunidadAsync(CancellationToken ct = default)
        => SendAsync<PaginaWebInfo>(HttpMethod.Delete, "ajustes/foto", null, ct);

    public Task<PerfilInfo> GetPerfilAsync(CancellationToken ct = default)
        => SendAsync<PerfilInfo>(HttpMethod.Get, "perfil", null, ct);

    public async Task<byte[]> DownloadFotoPerfilAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "perfil/foto");
        using var response = await SendRawAsync(request, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<byte[]> DownloadFotoComunidadAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "ajustes/foto");
        using var response = await SendRawAsync(request, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<PaginaWebInfo> UploadFotoComunidadAsync(string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
        using var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue(Comunidad.PaginaWeb.FotoTypes.GetValueOrDefault(Path.GetExtension(filePath).ToLowerInvariant(), "application/octet-stream"));
        using var form = new MultipartFormDataContent { { file, "foto", Path.GetFileName(filePath) } };
        using var request = new HttpRequestMessage(HttpMethod.Post, "ajustes/foto") { Content = form };
        using var response = await SendRawAsync(request, ct, withFieldErrors: true);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<PaginaWebInfo>>(JsonDefaults.Options, ct);
        return envelope?.Data ?? throw new ApiException(response.StatusCode, "empty_response", "No se pudo completar la operación en el servidor. Intenta de nuevo en unos minutos.");
    }

    public async Task UploadComprobanteAsync(Guid gastoId, Guid deviceId, string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
        using var file = new StreamContent(stream);
        var type = Gastos.ComprobanteStore.Types.GetValueOrDefault(Path.GetExtension(filePath).ToLowerInvariant(), "application/octet-stream");
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        using var form = new MultipartFormDataContent { { file, "archivo", Path.GetFileName(filePath) } };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"gastos/{gastoId}/comprobante") { Content = form };
        request.Headers.Add("X-Device-Id", deviceId.ToString());
        await SendRawAsync(request, ct);
    }

    public async Task<ComprobanteFile> DownloadComprobanteAsync(Guid gastoId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"gastos/{gastoId}/comprobante");
        using var response = await SendRawAsync(request, ct);
        var ext = response.Content.Headers.ContentType?.MediaType switch
        {
            "application/pdf" => "pdf",
            "image/png" => "png",
            _ => "jpg",
        };
        return new ComprobanteFile(await response.Content.ReadAsByteArrayAsync(ct), ext);
    }

    /// <summary>Petición sin cuerpo JSON (archivos); lanza ApiException si el servidor la rechaza.</summary>
    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct, bool withFieldErrors = false)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (HasSession)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Token);
        }

        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        ApiErrorEnvelope? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ApiErrorEnvelope>(JsonDefaults.Options, ct);
        }
        catch (System.Text.Json.JsonException)
        {
            // Respuesta que no viene de la API.
        }
        response.Dispose();
        throw new ApiException(response.StatusCode, error?.Error.Code ?? "http_error",
            error?.Error.Message ?? "No se pudo completar la operación en el servidor. Intenta de nuevo en unos minutos.",
            withFieldErrors ? FieldErrors(error?.Error.Details) : null);
    }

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
