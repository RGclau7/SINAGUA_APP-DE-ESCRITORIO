using Microsoft.EntityFrameworkCore;

namespace Sinagua.Core.Data;

/// <summary>
/// Cambio de comunidad en un equipo: cualquier cuenta puede entrar en cualquier equipo, pero la
/// base local guarda datos de una sola comunidad. Al entrar alguien de otra comunidad se borra
/// todo lo local y el equipo se registra de nuevo (otro id y otro prefijo de folio).
/// </summary>
public static class LocalData
{
    /// <summary>Cambios hechos en el equipo que el servidor aún no recibe.</summary>
    public static Task<int> PendingAsync(SinaguaDbContext db, CancellationToken ct = default)
        => db.Outbox.CountAsync(o => o.Status == OutboxStatus.Pending, ct);

    /// <summary>Borra los datos de la comunidad anterior, las credenciales guardadas y la identidad del equipo.</summary>
    public static async Task ResetAsync(SinaguaDbContext db, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var tables = db.Model.GetEntityTypes()
            .Where(t => t.ClrType != typeof(LocalSetting))
            .Select(t => t.GetTableName())
            .OfType<string>()
            .Distinct();
        foreach (var table in tables)
        {
            // Los nombres salen del modelo de EF, no de lo que escribe una persona.
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\"", ct);
#pragma warning restore EF1002
        }

        string[] keys = [SettingKeys.DeviceId, SettingKeys.CommunityId, SettingKeys.ReceiptPrefix, SettingKeys.ReceiptCounter,
            SettingKeys.PullCursor, SettingKeys.PullScope, SettingKeys.LastSyncAt];
        await db.Settings.Where(s => keys.Contains(s.Key)).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
    }
}
