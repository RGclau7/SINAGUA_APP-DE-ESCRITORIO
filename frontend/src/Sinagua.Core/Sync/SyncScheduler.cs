using Sinagua.Core.Connectivity;

namespace Sinagua.Core.Sync;

/// <summary>
/// Dispara la sincronización al recuperar la conexión y periódicamente mientras haya red.
/// </summary>
public sealed class SyncScheduler : IAsyncDisposable
{
    private readonly SyncService _sync;
    private readonly ConnectivityMonitor _connectivity;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public SyncScheduler(SyncService sync, ConnectivityMonitor connectivity)
    {
        _sync = sync;
        _connectivity = connectivity;
        _connectivity.StatusChanged += OnStatusChanged;
    }

    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(2);

    public void Start() => _loop ??= RunAsync(_cts.Token);

    public Task<SyncReport> SyncNowAsync() => _sync.RunOnceAsync(_cts.Token);

    private void OnStatusChanged(object? sender, bool online)
    {
        if (online)
        {
            _ = _sync.RunOnceAsync(_cts.Token);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (_connectivity.IsOnline)
            {
                await _sync.RunOnceAsync(ct);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _connectivity.StatusChanged -= OnStatusChanged;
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
