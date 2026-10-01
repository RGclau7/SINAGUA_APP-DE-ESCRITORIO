using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

public class SyncServiceTests
{
    private static async Task<Nota> RecordNotaAsync(TestDb testDb, string texto)
    {
        var nota = new Nota { Texto = texto };
        await using var db = testDb.CreateTestContext();
        db.Record(nota, SyncOp.Create);
        await db.SaveChangesAsync();
        return nota;
    }

    private class RecordingApplier : IChangeApplier
    {
        public List<ServerChange> Applied { get; } = [];

        public string Entity => "notas";

        public Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
        {
            Applied.Add(change);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Without_session_nothing_is_sent()
    {
        using var testDb = new TestDb();
        var api = new FakeApi { HasSession = false };
        await RecordNotaAsync(testDb, "x");

        var report = await new SyncService(testDb, api, []).RunOnceAsync();

        Assert.Equal(SyncState.NoSession, report.State);
        Assert.Empty(api.Pushes);
    }

    [Fact]
    public async Task Registers_device_once_and_stores_receipt_prefix()
    {
        using var testDb = new TestDb();
        var api = new FakeApi();
        var sync = new SyncService(testDb, api, []);

        await sync.RunOnceAsync();
        await sync.RunOnceAsync();

        Assert.Single(api.Registrations);
        await using var db = testDb.CreateDbContext();
        Assert.Equal("E07", await db.GetSettingAsync(SettingKeys.ReceiptPrefix));
        Assert.Equal(api.Registrations[0].Id.ToString(), await db.GetSettingAsync(SettingKeys.DeviceId));
        Assert.Equal(api.CommunityId.ToString(), await db.GetSettingAsync(SettingKeys.CommunityId));
    }

    [Fact]
    public async Task User_of_other_community_cannot_sync_this_device()
    {
        using var testDb = new TestDb();
        var api = new FakeApi();
        var sync = new SyncService(testDb, api, []);
        await sync.RunOnceAsync();
        await RecordNotaAsync(testDb, "de la comunidad del equipo");

        api.OtherCommunity = true;
        var report = await sync.RunOnceAsync();

        Assert.Equal(SyncState.Error, report.State);
        Assert.Equal(1, await sync.PendingCountAsync());
        Assert.Empty(api.Pushes);
    }

    [Fact]
    public async Task Pushes_pending_outbox_and_marks_results()
    {
        using var testDb = new TestDb();
        var ok = await RecordNotaAsync(testDb, "ok");
        var bad = await RecordNotaAsync(testDb, "bad");
        var api = new FakeApi
        {
            Decide = m => m.EntityId == bad.Id
                ? new PushResult(m.MutationId, "rejected", "conflict", "Gana el servidor")
                : new PushResult(m.MutationId, "accepted", null, null),
        };
        var sync = new SyncService(testDb, api, []);

        var report = await sync.RunOnceAsync();

        Assert.Equal(SyncState.Idle, report.State);
        Assert.Equal(1, report.Pushed);
        Assert.Equal(1, report.Rejected);
        Assert.Equal(0, await sync.PendingCountAsync());
        Assert.Equal("create", api.Pushes[0].Mutations[0].Op);

        await using var db = testDb.CreateDbContext();
        var rejected = await db.Outbox.SingleAsync(o => o.EntityId == bad.Id);
        Assert.Equal(OutboxStatus.Rejected, rejected.Status);
        Assert.Equal("conflict", rejected.RejectionCode);
        Assert.Equal(OutboxStatus.Accepted, (await db.Outbox.SingleAsync(o => o.EntityId == ok.Id)).Status);
    }

    [Fact]
    public async Task Offline_keeps_changes_pending_and_resends_later()
    {
        using var testDb = new TestDb();
        var api = new FakeApi();
        var sync = new SyncService(testDb, api, []);
        await sync.RunOnceAsync(); // registra el equipo
        await RecordNotaAsync(testDb, "sin red");

        api.Offline = true;
        var offline = await sync.RunOnceAsync();
        Assert.Equal(SyncState.Offline, offline.State);
        Assert.Equal(1, await sync.PendingCountAsync());

        api.Offline = false;
        var online = await sync.RunOnceAsync();
        Assert.Equal(1, online.Pushed);
        Assert.Equal(0, await sync.PendingCountAsync());
    }

    [Fact]
    public async Task Pull_applies_changes_and_advances_cursor_across_pages()
    {
        using var testDb = new TestDb();
        var api = new FakeApi();
        for (var i = 1; i <= SyncService.PullBatchSize + 3; i++)
        {
            api.ServerChanges.Add(new ServerChange(i, i % 2 == 0 ? "notas" : "otra", Guid.NewGuid(), "create", null, DateTimeOffset.UtcNow));
        }
        var applier = new RecordingApplier();
        var sync = new SyncService(testDb, api, [applier]);

        var report = await sync.RunOnceAsync();

        Assert.Equal(SyncService.PullBatchSize + 3, report.Pulled);
        Assert.Equal((SyncService.PullBatchSize + 3) / 2, applier.Applied.Count);
        await using var db = testDb.CreateDbContext();
        Assert.Equal((SyncService.PullBatchSize + 3).ToString(), await db.GetSettingAsync(SettingKeys.PullCursor));

        // Un segundo ciclo no vuelve a descargar lo mismo.
        Assert.Equal(0, (await sync.RunOnceAsync()).Pulled);
    }
}
