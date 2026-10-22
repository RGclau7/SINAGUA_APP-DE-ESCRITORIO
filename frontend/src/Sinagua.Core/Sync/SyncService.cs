using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sinagua.Core.Api;
using Sinagua.Core.Data;

namespace Sinagua.Core.Sync;

/// <summary>
/// Empuja la cola de salida y descarga los cambios del servidor desde el último cursor.
/// Corre en segundo plano; nunca bloquea a las pantallas.
/// </summary>
public class SyncService(
    IDbContextFactory<SinaguaDbContext> dbFactory,
    ISinaguaApi api,
    IEnumerable<IChangeApplier> appliers,
    ILogger<SyncService>? logger = null,
    IEnumerable<IAfterSyncStep>? afterSync = null)
{
    public const int PushBatchSize = 100;
    public const int PullBatchSize = 500;

    private readonly Dictionary<string, IChangeApplier> _appliers = appliers.ToDictionary(a => a.Entity);
    private readonly ILogger _logger = logger ?? NullLogger<SyncService>.Instance;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event EventHandler<SyncReport>? Completed;

    /// <summary>
    /// Si devuelve false no se sincroniza (el superadministrador no tiene datos de comunidad).
    /// Lo fija AuthService según la sesión.
    /// </summary>
    public Func<bool>? IsAllowed { get; set; }

    public async Task<int> PendingCountAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Outbox.CountAsync(o => o.Status == OutboxStatus.Pending, ct);
    }

    /// <summary>Un ciclo completo: registrar equipo si hace falta, push y pull.</summary>
    public async Task<SyncReport> RunOnceAsync(CancellationToken ct = default)
    {
        if (!await _gate.WaitAsync(0, ct))
        {
            return new SyncReport(SyncState.Running, Message: "Ya hay una sincronización en curso.");
        }

        try
        {
            var report = await RunCoreAsync(ct);
            Completed?.Invoke(this, report);
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncReport> RunCoreAsync(CancellationToken ct)
    {
        if (!api.HasSession)
        {
            return new SyncReport(SyncState.NoSession, Message: "Inicia sesión con internet para enviar tus cambios.");
        }
        if (IsAllowed?.Invoke() == false)
        {
            return new SyncReport(SyncState.Idle, Message: "El superadministrador no sincroniza datos de comunidades.");
        }

        try
        {
            var deviceId = await EnsureDeviceRegisteredAsync(ct);
            var (pushed, rejected) = await PushAsync(deviceId, ct);
            var pulled = await PullAsync(deviceId, ct);
            foreach (var step in afterSync ?? [])
            {
                await step.RunAsync(deviceId, ct);
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await db.SetSettingAsync(SettingKeys.LastSyncAt, DateTimeOffset.UtcNow.ToString("O"), ct);
            await db.SaveChangesAsync(ct);

            return new SyncReport(SyncState.Idle, pushed, rejected, pulled);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogInformation(ex, "Sin conexión durante la sincronización; se reintentará");
            return new SyncReport(SyncState.Offline, Message: "Sin internet: tus cambios están guardados en este equipo y se enviarán cuando vuelva la conexión.");
        }
        catch (System.Text.Json.JsonException ex)
        {
            _logger.LogError(ex, "Respuesta de la API con formato inesperado");
            return new SyncReport(SyncState.Error, Message: "Hubo un problema al comunicarse con el servidor. Tus cambios siguen guardados en este equipo; intenta más tarde.");
        }
        catch (ApiException ex)
        {
            _logger.LogWarning(ex, "La API rechazó la sincronización: {Code}", ex.Code);
            return new SyncReport(SyncState.Error, Message: ex.Message, ErrorCode: ex.Code);
        }
    }

    /// <summary>
    /// El id del equipo se genera localmente la primera vez; el servidor le asigna el prefijo de
    /// folio y lo liga a la comunidad del usuario que lo registra. Si después inicia sesión alguien
    /// de otra comunidad, el servidor rechaza la sincronización (device_other_community).
    /// </summary>
    public async Task<Guid> EnsureDeviceRegisteredAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var deviceId = Guid.Parse(await db.GetSettingAsync(SettingKeys.DeviceId, ct) ?? Guid.NewGuid().ToString());
        await db.SetSettingAsync(SettingKeys.DeviceId, deviceId.ToString(), ct);

        if (await db.GetSettingAsync(SettingKeys.ReceiptPrefix, ct) is null)
        {
            var name = await db.GetSettingAsync(SettingKeys.DeviceName, ct) ?? Environment.MachineName;
            var device = await api.RegisterDeviceAsync(new RegisterDeviceRequest(deviceId, name), ct);
            var localCommunity = await db.GetSettingAsync(SettingKeys.CommunityId, ct);
            if (localCommunity is not null && localCommunity != device.CommunityId.ToString())
            {
                throw new ApiException(System.Net.HttpStatusCode.Conflict, "device_other_community",
                    "Este equipo guarda datos de otra comunidad.");
            }

            await db.SetSettingAsync(SettingKeys.CommunityId, device.CommunityId.ToString(), ct);
            await db.SetSettingAsync(SettingKeys.ReceiptPrefix, device.ReceiptPrefix, ct);
        }

        await db.SaveChangesAsync(ct);
        return deviceId;
    }

    private async Task<(int Pushed, int Rejected)> PushAsync(Guid deviceId, CancellationToken ct)
    {
        int pushed = 0, rejected = 0;

        while (true)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var batch = await db.Outbox
                .Where(o => o.Status == OutboxStatus.Pending)
                .OrderBy(o => o.Sequence)
                .Take(PushBatchSize)
                .ToListAsync(ct);

            if (batch.Count == 0)
            {
                return (pushed, rejected);
            }

            foreach (var message in batch)
            {
                message.Attempts++;
            }

            var request = new PushRequest(deviceId, batch.Select(ToMutation).ToList());
            PushResponse response;
            try
            {
                response = await api.PushAsync(request, ct);
            }
            catch (Exception ex)
            {
                foreach (var message in batch)
                {
                    message.LastError = ex.Message;
                }
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }

            var results = response.Results.ToDictionary(r => r.MutationId);
            foreach (var message in batch)
            {
                if (!results.TryGetValue(message.Id, out var result))
                {
                    continue; // Se reintenta en el siguiente ciclo.
                }

                message.ProcessedAt = DateTimeOffset.UtcNow;
                if (result.Accepted)
                {
                    message.Status = OutboxStatus.Accepted;
                    message.ServerNotices = result.Notices is { Count: > 0 } notices
                        ? string.Join(" ", notices.Select(n => n.Message))
                        : null;
                    pushed++;
                }
                else
                {
                    message.Status = OutboxStatus.Rejected;
                    message.RejectionCode = result.Code;
                    message.RejectionMessage = result.Message;
                    rejected++;
                }
            }

            await db.SaveChangesAsync(ct);

            if (results.Count < batch.Count)
            {
                return (pushed, rejected);
            }
        }
    }

    private async Task<int> PullAsync(Guid deviceId, CancellationToken ct)
    {
        var pulled = 0;

        while (true)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var cursor = long.Parse(await db.GetSettingAsync(SettingKeys.PullCursor, ct) ?? "0");

            var page = await api.PullAsync(deviceId, cursor, PullBatchSize, ct);

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Otro usuario con otros permisos en este equipo: se borra lo que ya no puede ver
            // y se descarga todo de nuevo desde el cursor 0.
            var storedScope = await db.GetSettingAsync(SettingKeys.PullScope, ct);
            if (page.Scope is not null && page.Scope != storedScope)
            {
                await db.SetSettingAsync(SettingKeys.PullScope, page.Scope, ct);
                if (storedScope is not null || cursor != 0)
                {
                    // Se borra lo que ya no puede ver y lo que solo ve en parte (antes o ahora):
                    // por ejemplo, al cobrador le cambiaron sus viviendas asignadas.
                    foreach (var applier in _appliers.Values.Where(a => IsHidden(page.Scope, a.Entity)
                                 || IsRestricted(page.Scope, a.Entity) || (storedScope is not null && IsRestricted(storedScope, a.Entity))))
                    {
                        await applier.ClearAsync(db, ct);
                    }
                    await db.SetSettingAsync(SettingKeys.PullCursor, "0", ct);
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    continue;
                }
            }
            foreach (var change in page.Changes)
            {
                if (_appliers.TryGetValue(change.Entity, out var applier))
                {
                    await applier.ApplyAsync(db, change, ct);
                }
                else
                {
                    // Aún no hay módulo local para esta entidad. Al agregarlo, reiniciar el cursor
                    // para descargar su historial completo.
                    _logger.LogDebug("Cambio de entidad sin applier: {Entity}", change.Entity);
                }
            }

            // El cursor avanza en la misma transacción que los cambios aplicados.
            await db.SetSettingAsync(SettingKeys.PullCursor, page.NextCursor.ToString(), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            pulled += page.Changes.Count;
            if (!page.HasMore)
            {
                return pulled;
            }
        }
    }

    /// <summary>scope: "all" o "hidden:a,b", y opcionalmente "|restricted:x,y:huella".</summary>
    private static bool IsHidden(string scope, string entity)
    {
        var main = scope.Split('|')[0];
        return main.StartsWith("hidden:", StringComparison.Ordinal) && main["hidden:".Length..].Split(',').Contains(entity);
    }

    private static bool IsRestricted(string scope, string entity)
    {
        var part = scope.Split('|').FirstOrDefault(p => p.StartsWith("restricted:", StringComparison.Ordinal));
        return part is not null && part["restricted:".Length..].Split(':')[0].Split(',').Contains(entity);
    }

    private static PushMutation ToMutation(OutboxMessage m) => new(
        m.Id,
        m.Entity,
        m.EntityId,
        m.Op.ToString().ToLowerInvariant(),
        JsonDocument.Parse(m.PayloadJson).RootElement.Clone(),
        m.OccurredAt);
}
