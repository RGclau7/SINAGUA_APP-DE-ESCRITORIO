using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Data;

namespace Sinagua.Core.Tests;

public class OutboxTests
{
    [Fact]
    public async Task Record_saves_entity_and_outbox_message_together()
    {
        using var testDb = new TestDb();
        var nota = new Nota { Texto = "Cobro", Monto = 150.50m };

        await using (var db = testDb.CreateTestContext())
        {
            db.Record(nota, SyncOp.Create);
            await db.SaveChangesAsync();
        }

        await using var check = testDb.CreateTestContext();
        Assert.NotNull(await check.Notas.FindAsync(nota.Id));
        var message = Assert.Single(await check.Outbox.ToListAsync());
        Assert.Equal("notas", message.Entity);
        Assert.Equal(nota.Id, message.EntityId);
        Assert.Equal(OutboxStatus.Pending, message.Status);

        var payload = JsonDocument.Parse(message.PayloadJson).RootElement;
        Assert.Equal(150.50m, payload.GetProperty("monto").GetDecimal());
        Assert.Equal(nota.Id, payload.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Outbox_sequence_preserves_write_order()
    {
        using var testDb = new TestDb();
        var a = new Nota { Texto = "a" };
        var b = new Nota { Texto = "b" };

        await using (var db = testDb.CreateTestContext())
        {
            db.Record(a, SyncOp.Create);
            db.Record(b, SyncOp.Create);
            await db.SaveChangesAsync();
        }
        await using (var db = testDb.CreateTestContext())
        {
            a.Texto = "a2";
            db.Record(a, SyncOp.Update);
            await db.SaveChangesAsync();
        }

        await using var check = testDb.CreateTestContext();
        var ordered = await check.Outbox.OrderBy(o => o.Sequence).Select(o => new { o.EntityId, o.Op }).ToListAsync();
        Assert.Equal([(a.Id, SyncOp.Create), (b.Id, SyncOp.Create), (a.Id, SyncOp.Update)], ordered.Select(o => (o.EntityId, o.Op)));
    }
}
