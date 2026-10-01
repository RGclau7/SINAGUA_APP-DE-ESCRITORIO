using Sinagua.Core.Api;

namespace Sinagua.Core.Tests;

public class FakeApi : ISinaguaApi
{
    public bool HasSession { get; set; } = true;

    public bool Offline { get; set; }

    public List<PushRequest> Pushes { get; } = [];

    public List<RegisterDeviceRequest> Registrations { get; } = [];

    public Func<PushMutation, PushResult>? Decide { get; set; }

    public Guid CommunityId { get; set; } = Guid.NewGuid();

    /// <summary>Simula que el usuario en sesión es de otra comunidad que el equipo.</summary>
    public bool OtherCommunity { get; set; }

    public List<ServerChange> ServerChanges { get; } = [];

    public Task<HealthResponse> HealthAsync(CancellationToken ct = default)
    {
        ThrowIfOffline();
        return Task.FromResult(new HealthResponse("ok", "SINAGUA", "v1", DateTimeOffset.UtcNow));
    }

    public Task<DeviceResponse> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        Registrations.Add(request);
        return Task.FromResult(new DeviceResponse(request.Id, request.Name, "E07", true, CommunityId));
    }

    public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default)
    {
        ThrowIfOffline();
        ThrowIfOtherCommunity();
        Pushes.Add(request);
        var results = request.Mutations
            .Select(m => Decide?.Invoke(m) ?? new PushResult(m.MutationId, "accepted", null, null))
            .ToList();
        return Task.FromResult(new PushResponse(results, DateTimeOffset.UtcNow));
    }

    public Task<PullResponse> PullAsync(Guid deviceId, long cursor, int limit, CancellationToken ct = default)
    {
        ThrowIfOffline();
        var page = ServerChanges.Where(c => c.Cursor > cursor).OrderBy(c => c.Cursor).Take(limit + 1).ToList();
        var hasMore = page.Count > limit;
        page = page.Take(limit).ToList();
        return Task.FromResult(new PullResponse(page, page.LastOrDefault()?.Cursor ?? cursor, hasMore, DateTimeOffset.UtcNow));
    }

    private void ThrowIfOtherCommunity()
    {
        if (OtherCommunity)
        {
            throw new ApiException(System.Net.HttpStatusCode.Forbidden, "device_other_community", "Este equipo pertenece a otra comunidad.");
        }
    }

    private void ThrowIfOffline()
    {
        if (Offline)
        {
            throw new HttpRequestException("Sin red");
        }
    }
}
