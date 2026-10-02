namespace Sinagua.Core.Sync;

public enum SyncState
{
    Idle,
    Running,
    Offline,
    NoSession,
    Error,
}

/// <param name="ErrorCode">Código de la API cuando State es Error (ej. account_inactive, unauthenticated).</param>
public record SyncReport(SyncState State, int Pushed = 0, int Rejected = 0, int Pulled = 0, string? Message = null, string? ErrorCode = null);
