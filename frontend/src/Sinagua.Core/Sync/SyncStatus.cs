namespace Sinagua.Core.Sync;

public enum SyncState
{
    Idle,
    Running,
    Offline,
    NoSession,
    Error,
}

public record SyncReport(SyncState State, int Pushed = 0, int Rejected = 0, int Pulled = 0, string? Message = null);
