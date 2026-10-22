using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sinagua.Core.Api;

namespace Sinagua.Core.Connectivity;

/// <summary>
/// Sondea /api/v1/health para saber si hay conexión con el servidor (no solo con internet).
/// </summary>
public sealed class ConnectivityMonitor(ISinaguaApi api, ILogger<ConnectivityMonitor>? logger = null) : IAsyncDisposable
{
    private readonly ILogger _logger = logger ?? NullLogger<ConnectivityMonitor>.Instance;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public bool IsOnline { get; private set; }

    public event EventHandler<bool>? StatusChanged;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = RunAsync(_cts.Token);
    }

    /// <summary>Hace una comprobación inmediata y devuelve el estado.</summary>
    public async Task<bool> CheckNowAsync(CancellationToken ct = default)
    {
        bool online;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            var health = await api.HealthAsync(timeout.Token).ConfigureAwait(false);
            online = health.Status == "ok";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogDebug(ex, "Servidor no disponible");
            online = false;
        }

        if (online != IsOnline)
        {
            IsOnline = online;
            StatusChanged?.Invoke(this, online);
        }

        return online;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            await CheckNowAsync(ct).ConfigureAwait(false);
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    public async ValueTask DisposeAsync()
    {
        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync();
        try
        {
            if (_loop is not null)
            {
                await _loop;
            }
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
    }
}
