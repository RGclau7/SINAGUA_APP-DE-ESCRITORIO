namespace Sinagua.Core.Data;

/// <summary>Valores locales del equipo: id del equipo, prefijo de folio, cursor de sincronización...</summary>
public class LocalSetting
{
    public required string Key { get; set; }

    public string? Value { get; set; }
}

public static class SettingKeys
{
    public const string DeviceId = "device.id";
    public const string DeviceName = "device.name";

    /// <summary>Comunidad dueña de este equipo; la base local solo guarda datos de ella.</summary>
    public const string CommunityId = "device.community_id";
    public const string ReceiptPrefix = "device.receipt_prefix";
    public const string ReceiptCounter = "device.receipt_counter";
    public const string PullCursor = "sync.pull_cursor";
    public const string LastSyncAt = "sync.last_sync_at";
}
