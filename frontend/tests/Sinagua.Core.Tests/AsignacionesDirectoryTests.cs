using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Tests;

public sealed class AsignacionesDirectoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly AsignacionesDirectory _asignaciones;
    private readonly PadronDirectory _padron;
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly Guid _jose = Guid.NewGuid();
    private readonly Guid _rosa = Guid.NewGuid();

    public AsignacionesDirectoryTests()
    {
        _asignaciones = new AsignacionesDirectory(_db);
        _padron = new PadronDirectory(_db, new NoDebts());
        using var db = _db.CreateDbContext();
        db.Users.Add(new LocalUser { Id = _jose, Name = "José Martínez", Email = "jose@x.mx", Role = Panels.Cobrador, IsActive = true });
        db.Users.Add(new LocalUser { Id = _rosa, Name = "Rosa Luna", Email = "rosa@x.mx", Role = Panels.Cobrador, IsActive = true });
        db.Users.Add(new LocalUser { Id = Guid.NewGuid(), Name = "Otra Admin", Email = "o@x.mx", Role = Panels.Admin, IsActive = true });
        db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private async Task<Guid> ViviendaAsync(string given, string address)
    {
        var familia = (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, address, null, null, null, new HabitanteForm(given, "López", null, "4151112233")))).Id!.Value;
        await using var db = _db.CreateDbContext();
        return (await db.Familias.FindAsync(familia))!.ViviendaId;
    }

    [Fact]
    public async Task Assigning_moves_viviendas_and_only_queues_the_new_assignment()
    {
        var calle1 = await ViviendaAsync("Ana", "Calle 1");
        var calle2 = await ViviendaAsync("Beto", "Calle 2");

        var result = await _asignaciones.AssignAsync(_admin, _jose, [calle1, calle2]);
        Assert.True(result.Success, result.Error);
        Assert.Equal("Se asignaron 2 vivienda(s) a José Martínez.", result.Notice);
        Assert.Equal("Esas viviendas ya son de José Martínez.", (await _asignaciones.AssignAsync(_admin, _jose, [calle1])).Error);

        var cobradores = await _asignaciones.ListCobradoresAsync(_admin);
        Assert.Equal(["José Martínez", "Rosa Luna"], cobradores.Select(c => c.Cobrador.Name));
        Assert.Equal(2, cobradores[0].Viviendas);

        var moved = await _asignaciones.AssignAsync(_admin, _rosa, [calle1]);
        Assert.Equal("Se asignaron 1 vivienda(s) a Rosa Luna. 1 tenían otro cobrador y se le quitaron.", moved.Notice);
        Assert.Equal(["Calle 2"], (await _asignaciones.AssignedAsync(_admin, _jose)).Select(r => r.Vivienda.Address));
        var options = await _asignaciones.ViviendasAsync(_admin);
        Assert.Equal("Rosa Luna", options.Single(o => o.Vivienda.Id == calle1).CobradorName);

        await using var db = _db.CreateDbContext();
        var outbox = await db.Outbox.Where(o => o.Entity == "asignaciones").OrderBy(o => o.Sequence).ToListAsync();
        Assert.Equal(3, outbox.Count);
        Assert.All(outbox, o => Assert.Equal(SyncOp.Create, o.Op));
        var payload = JsonDocument.Parse(outbox[^1].PayloadJson).RootElement;
        Assert.Equal(_rosa, payload.GetProperty("cobrador_id").GetGuid());
        Assert.Equal(calle1, payload.GetProperty("vivienda_id").GetGuid());
        Assert.Equal(2, await db.Asignaciones.CountAsync(a => a.ViviendaId == calle1));
    }

    [Fact]
    public async Task Ending_and_reassigning_all()
    {
        var calle1 = await ViviendaAsync("Ana", "Calle 1");
        var calle2 = await ViviendaAsync("Beto", "Calle 2");
        await _asignaciones.AssignAsync(_admin, _jose, [calle1, calle2]);

        var asignacion = (await _asignaciones.AssignedAsync(_admin, _jose))[0].Asignacion;
        Assert.True((await _asignaciones.EndAsync(_admin, asignacion.Id)).Success);
        Assert.Equal("Esta asignación ya terminó.", (await _asignaciones.EndAsync(_admin, asignacion.Id)).Error);
        Assert.Single(await _asignaciones.ViviendasAsync(_admin, onlyWithoutCobrador: true));

        var all = await _asignaciones.ReassignAllAsync(_admin, _jose, _rosa);
        Assert.Equal("1 vivienda(s) pasaron a otro cobrador.", all.Notice);
        Assert.Empty(await _asignaciones.AssignedAsync(_admin, _jose));
        Assert.Equal("Este cobrador no tiene viviendas asignadas.", (await _asignaciones.ReassignAllAsync(_admin, _jose, _rosa)).Error);
    }

    [Fact]
    public async Task Inactive_or_non_cobrador_cannot_receive_viviendas()
    {
        var calle1 = await ViviendaAsync("Ana", "Calle 1");
        await using (var db = _db.CreateDbContext())
        {
            (await db.Users.FindAsync(_rosa))!.IsActive = false;
            await db.SaveChangesAsync();
        }

        Assert.Equal("Rosa Luna está desactivado; actívelo antes de asignarle viviendas.", (await _asignaciones.AssignAsync(_admin, _rosa, [calle1])).Error);
        Assert.Equal("Elija un cobrador de la comunidad.", (await _asignaciones.AssignAsync(_admin, _admin.UserId, [calle1])).Error);
        Assert.Equal("Elija al menos una vivienda.", (await _asignaciones.AssignAsync(_admin, _jose, [])).Error);
    }

    [Fact]
    public async Task Cobrador_sees_his_viviendas_with_titular_phone_and_debt()
    {
        var cobrador = new UserSession(_jose, "José Martínez", "jose@x.mx", Panels.Cobrador, [Panels.Cobrador], _admin.CommunityId, "San Isidro", false);
        var calle1 = await ViviendaAsync("Ana", "Calle 1");
        await ViviendaAsync("Beto", "Calle 2");
        await _asignaciones.AssignAsync(_admin, _jose, [calle1]);
        var cuotas = new CuotasDirectory(_db);
        var today = DateTime.Today;
        await cuotas.CreateCuotaAsync(_admin, "150", today.Year, today.Month, null);
        await cuotas.GenerateAsync(_admin, today.Year, today.Month);

        var page = await _asignaciones.MyViviendasAsync(cobrador);
        var row = Assert.Single(page.Rows);
        Assert.Equal("Calle 1", row.Vivienda.Address);
        var familia = Assert.Single(row.Familias);
        Assert.Equal("Ana López", familia.HeadName);
        Assert.Equal("4151112233", familia.HeadPhone);
        Assert.Equal(15000, familia.PendingCents);
        Assert.Empty((await _asignaciones.MyViviendasAsync(cobrador, "calle 2")).Rows);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _asignaciones.MyViviendasAsync(_admin));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _asignaciones.ListCobradoresAsync(cobrador));
    }

    [Fact]
    public async Task Restricted_scope_change_clears_and_downloads_again()
    {
        var api = new FakeApi { Scope = "hidden:usuarios|restricted:viviendas:aaa" };
        var sync = new SyncService(_db, api, [new ViviendasChangeApplier(), new AsignacionesChangeApplier()]);
        var vivienda = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "viviendas", vivienda, "create",
            JsonDocument.Parse($$"""{"id":"{{vivienda}}","address":"Calle 9","is_active":true}""").RootElement.Clone(), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();
        await using (var db = _db.CreateDbContext())
        {
            Assert.Equal(1, await db.Viviendas.CountAsync(v => v.Id == vivienda));
        }

        // Le quitaron esa vivienda: cambia la huella y el servidor ya no la manda.
        api.Scope = "hidden:usuarios|restricted:viviendas:bbb";
        api.HiddenEntities.Add("viviendas");
        await sync.RunOnceAsync();
        await using (var db = _db.CreateDbContext())
        {
            Assert.Equal(0, await db.Viviendas.CountAsync(v => v.Id == vivienda));
        }
    }

    [Fact]
    public void Assignment_log_reads_as_a_sentence()
    {
        var entry = new Audit.AuditEntry
        {
            Id = 1, Action = "asignacion.created", UserName = "Ana", CreatedAt = "2026-10-03T10:00:00Z", Label = "", Category = "cobradores",
            DataJson = """{"cobrador":"Rosa Luna","address":"Calle 1","previous_cobrador":"José Martínez"}""",
        };
        var d = Audit.AuditDescriber.Describe(entry);
        Assert.Equal("Ana asignó Calle 1 a Rosa Luna.", d.Sentence);
        Assert.Contains("Antes la cobraba José Martínez.", d.Notes);
    }
}
