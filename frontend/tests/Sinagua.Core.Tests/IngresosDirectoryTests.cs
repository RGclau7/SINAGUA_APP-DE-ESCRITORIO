using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

/// <summary>Ingresos extras (M8): categorías que crea la comunidad, cada una con su saldo.</summary>
public sealed class IngresosDirectoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly IngresosDirectory _ingresos;

    public IngresosDirectoryTests()
    {
        _ingresos = new IngresosDirectory(_db);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Categories_are_funds_with_their_own_balance_and_voids_lower_it()
    {
        var banos = (await _ingresos.CreateCategoriaAsync(_admin, "Baños comunitarios", "Uso de los baños")).Id!.Value;
        var salon = (await _ingresos.CreateCategoriaAsync(_admin, "Renta del salón", null)).Id!.Value;
        Assert.Equal("Ya existe la categoría banos COMUNITARIOS.", (await _ingresos.CreateCategoriaAsync(_admin, "banos COMUNITARIOS", null)).Error);

        var today = _ingresos.Today;
        Assert.True((await _ingresos.RegisterAsync(_admin, banos, "250", today, "Domingo")).Success);
        var doble = (await _ingresos.RegisterAsync(_admin, banos, "$1,000.50", today.AddDays(-1), null)).Id!.Value;
        Assert.True((await _ingresos.RegisterAsync(_admin, salon, "500", today, null)).Success);

        var saldos = (await _ingresos.CategoriasAsync(_admin)).ToDictionary(c => c.Categoria.Name, c => c.SaldoCents);
        Assert.Equal(125050, saldos["Baños comunitarios"]);
        Assert.Equal(50000, saldos["Renta del salón"]);

        Assert.True((await new MovementVoider(_db).VoidAsync<LocalIngreso>(_admin, doble, "Se registró dos veces")).Success);
        Assert.Equal(25000, (await _ingresos.CategoriasAsync(_admin)).Single(c => c.Categoria.Id == banos).SaldoCents);

        var page = await _ingresos.ListAsync(_admin, banos);
        Assert.Equal(2, page.Total);
        Assert.Equal(25000, page.TotalCents);
        Assert.Equal("Domingo", page.Rows[0].Ingreso.Note);
        Assert.Single((await _ingresos.ListAsync(_admin, search: "DOMINGO")).Rows);

        await using var db = _db.CreateDbContext();
        Assert.Equal(["categorias_ingreso", "categorias_ingreso", "ingresos", "ingresos", "ingresos", "ingresos"],
            await db.Outbox.OrderBy(o => o.Sequence).Select(o => o.Entity).ToListAsync());
        Assert.Equal(SyncOp.Void, (await db.Outbox.OrderBy(o => o.Sequence).LastAsync()).Op);
    }

    [Theory]
    [InlineData(null, "100", "Elija la categoría del ingreso.")]
    [InlineData("x", "", "Escriba el monto.")]
    [InlineData("x", "cien", "Escriba el monto en pesos, por ejemplo 250 o 250.50.")]
    [InlineData("x", "0", "Escriba el monto en pesos, por ejemplo 250 o 250.50.")]
    public async Task Bad_ingresos_are_explained(string? categoria, string amount, string error)
    {
        var id = (await _ingresos.CreateCategoriaAsync(_admin, "Donativos", null)).Id;
        var result = await _ingresos.RegisterAsync(_admin, categoria is null ? null : id, amount, _ingresos.Today, null);
        Assert.Equal(error, result.Error);
    }

    [Fact]
    public async Task Inactive_category_and_future_date_are_rejected()
    {
        var id = (await _ingresos.CreateCategoriaAsync(_admin, "Donativos", null)).Id!.Value;
        Assert.Equal("La fecha no puede ser futura.", (await _ingresos.RegisterAsync(_admin, id, "10", _ingresos.Today.AddDays(2), null)).Error);

        Assert.True((await _ingresos.UpdateCategoriaAsync(_admin, id, "Donativos", null, isActive: false)).Success);
        Assert.Equal("La categoría Donativos ya no se usa; actívela para registrar ingresos.",
            (await _ingresos.RegisterAsync(_admin, id, "10", _ingresos.Today, null)).Error);
        // Fase 3: el cobrador ve y registra entradas, pero no crea fondos.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _ingresos.CreateCategoriaAsync(
            new UserSession(Guid.NewGuid(), "José", "j@x.mx", Panels.Cobrador, [Panels.Cobrador], _admin.CommunityId, "San Isidro", false), "Otra", null));
    }

    [Fact]
    public async Task Server_changes_bring_categories_and_voided_ingresos()
    {
        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new CategoriasIngresoChangeApplier(), new IngresosChangeApplier()]);
        var categoria = Guid.NewGuid();
        var ingreso = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "categorias_ingreso", categoria, "create",
            JsonDocument.Parse("""{"name":"Baños comunitarios","description":null,"is_active":true}""").RootElement.Clone(), DateTimeOffset.UtcNow));
        api.ServerChanges.Add(new ServerChange(2, "ingresos", ingreso, "void", JsonDocument.Parse($$"""
            {"categoria_id":"{{categoria}}","amount_cents":18500,"received_on":"2026-10-04","note":"Tianguis","recorded_by":"{{_admin.UserId}}",
             "voided_at":"2026-10-05T10:00:00+00:00","void_reason":"Duplicado"}
            """).RootElement.Clone(), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();

        var row = Assert.Single(await _ingresos.CategoriasAsync(_admin));
        Assert.Equal("Baños comunitarios", row.Categoria.Name);
        Assert.Equal(0, row.SaldoCents);
        var listed = Assert.Single((await _ingresos.ListAsync(_admin)).Rows);
        Assert.True(listed.Ingreso.IsVoided);
        Assert.Equal("04/10/2026", IngresosDirectory.DateLabel(listed.Ingreso.ReceivedOn));
    }
}
