using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

public sealed class AuditTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana López", "admin@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly Guid _ana = Guid.NewGuid();
    private readonly Guid _jose = Guid.NewGuid();

    public void Dispose() => _db.Dispose();

    private static ServerChange Entry(long id, string action, string category, Guid? user, string name, string when)
        => new(id, "bitacora", Guid.NewGuid(), "create", JsonDocument.Parse($$"""
            {"id":{{id}},"created_at":"{{when}}","action":"{{action}}","label":"L{{id}}","category":"{{category}}",
             "entity":"users","entity_id":"abc","user_id":{{(user is null ? "null" : $"\"{user}\"")}},"user_name":"{{name}}",
             "data":{"reason":"x"},"hash":"h{{id}}"}
            """).RootElement, DateTimeOffset.UtcNow);

    private async Task SeedAsync()
    {
        var api = new FakeApi();
        api.ServerChanges.Add(Entry(1, "auth.login", "acceso", _ana, "Ana López", "2026-09-30T15:00:00+00:00"));
        api.ServerChanges.Add(Entry(2, "user.created", "usuarios", _ana, "Ana López", "2026-10-01T15:00:00+00:00"));
        api.ServerChanges.Add(Entry(3, "movement.voided", "anulaciones", _jose, "José Ruiz", "2026-10-02T15:00:00+00:00"));
        await new SyncService(_db, api, [new AuditChangeApplier()]).RunOnceAsync();
    }

    [Fact]
    public async Task Log_arrives_with_sync_and_is_kept_read_only()
    {
        await SeedAsync();
        await SeedAsync(); // la misma entrada otra vez no se duplica

        await using var db = _db.CreateDbContext();
        Assert.Equal(3, await db.AuditEntries.CountAsync());
        var voided = await db.AuditEntries.FindAsync(3L);
        Assert.Equal("anulaciones", voided!.Category);
        Assert.Equal("José Ruiz", voided.UserName);
        Assert.Contains("reason", voided.DataJson);
    }

    [Fact]
    public async Task Filters_by_user_type_and_dates_newest_first()
    {
        await SeedAsync();
        var query = new AuditQuery(_db);

        Assert.Equal([3L, 2L, 1L], (await query.SearchAsync(_admin, new AuditFilter())).Entries.Select(e => e.Id));
        Assert.Equal([2L, 1L], (await query.SearchAsync(_admin, new AuditFilter(UserId: _ana))).Entries.Select(e => e.Id));
        Assert.Equal([3L], (await query.SearchAsync(_admin, new AuditFilter(Category: "anulaciones"))).Entries.Select(e => e.Id));
        Assert.Equal(0, (await query.SearchAsync(_admin, new AuditFilter(From: new DateOnly(2030, 1, 1)))).Total);
        Assert.Equal(["Ana López", "José Ruiz"], (await query.UsersAsync(_admin)).Select(u => u.Name));
    }

    [Fact]
    public async Task Only_admins_consult_the_log()
    {
        var cobrador = _admin with { Panel = Panels.Cobrador };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new AuditQuery(_db).SearchAsync(cobrador, new AuditFilter()));
    }

    [Fact]
    public async Task Log_is_cleared_when_user_without_permission_uses_the_device()
    {
        await SeedAsync();
        var api = new FakeApi { Scope = "hidden:bitacora,usuarios" };
        api.HiddenEntities.Add("bitacora");

        await new SyncService(_db, api, [new AuditChangeApplier()]).RunOnceAsync();

        await using var db = _db.CreateDbContext();
        Assert.Equal(0, await db.AuditEntries.CountAsync());
    }

    [Fact]
    public async Task Movement_is_voided_offline_with_reason_and_queued_as_void()
    {
        var pago = new PagoPrueba { Monto = 150m };
        await using (var db = _db.CreateTestContext())
        {
            db.PagosPrueba.Add(pago);
            await db.SaveChangesAsync();
        }
        var voider = new MovementVoider(_db);

        Assert.Equal("El motivo de la anulación es obligatorio (mínimo 5 caracteres).", (await voider.VoidAsync<PagoPrueba>(_admin, pago.Id, " no ")).Error);
        Assert.Equal("Solo el administrador puede anular movimientos.",
            (await voider.VoidAsync<PagoPrueba>(_admin with { Panel = Panels.Cobrador }, pago.Id, "Cobro duplicado")).Error);

        Assert.True((await voider.VoidAsync<PagoPrueba>(_admin, pago.Id, "  Cobro   duplicado ")).Success);
        Assert.Equal("Este movimiento ya está anulado.", (await voider.VoidAsync<PagoPrueba>(_admin, pago.Id, "Otra vez")).Error);

        await using var check = _db.CreateTestContext();
        var saved = await check.PagosPrueba.SingleAsync();
        Assert.True(saved.IsVoided);
        Assert.Equal(150m, saved.Monto);
        var message = await check.Outbox.SingleAsync();
        Assert.Equal(SyncOp.Void, message.Op);
        Assert.Equal("Cobro duplicado", JsonDocument.Parse(message.PayloadJson).RootElement.GetProperty("void_reason").GetString());

        // Así viaja al servidor.
        var api = new FakeApi();
        await new SyncService(_db, api, []).RunOnceAsync();
        Assert.Equal("void", api.Pushes.Single().Mutations.Single().Op);
    }
}
