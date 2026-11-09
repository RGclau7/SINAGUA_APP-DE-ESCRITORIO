using System.Text.Json;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Gastos;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

/// <summary>Gastos (M9): cada uno sale de un fondo y baja su saldo; el comprobante se sube después.</summary>
public sealed class GastosDirectoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sinagua-test-" + Guid.NewGuid());
    private readonly GastosDirectory _gastos;
    private readonly IngresosDirectory _ingresos;

    public GastosDirectoryTests()
    {
        _gastos = new GastosDirectory(_db, new ComprobanteStore(_folder));
        _ingresos = new IngresosDirectory(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private string Ticket()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ticket-{Guid.NewGuid()}.pdf");
        File.WriteAllText(path, "%PDF-1.4");
        return path;
    }

    [Fact]
    public async Task Expense_lowers_its_fund_and_cannot_exceed_it()
    {
        var banos = (await _ingresos.CreateCategoriaAsync(_admin, "Baños comunitarios", null)).Id!.Value;
        await _ingresos.RegisterAsync(_admin, banos, "500", _ingresos.Today, null);

        Assert.Equal("En Baños comunitarios solo hay $500.00; no alcanza para este gasto.",
            (await _gastos.RegisterAsync(_admin, banos, "Pintura", "600", _gastos.Today, null)).Error);
        Assert.Equal("En Cuotas del agua solo hay $0.00; no alcanza para este gasto.",
            (await _gastos.RegisterAsync(_admin, null, "Luz", "1", _gastos.Today, null)).Error);

        var id = (await _gastos.RegisterAsync(_admin, banos, "Papel y jabón", "120", _gastos.Today, null, Ticket())).Id!.Value;
        var fondos = await _gastos.FondosAsync(_admin);
        Assert.Equal(["Cuotas del agua", "Baños comunitarios"], fondos.Select(f => f.Name));
        Assert.Equal(38000, fondos[1].SaldoCents);
        Assert.Equal(38000, (await _ingresos.CategoriasAsync(_admin))[0].SaldoCents);

        var row = Assert.Single((await _gastos.ListAsync(_admin, FondoFilter.De(banos))).Rows);
        Assert.True(row.Gasto.ComprobantePending);
        Assert.True(File.Exists(row.Gasto.ComprobantePath));
        Assert.Empty((await _gastos.ListAsync(_admin, FondoFilter.Cuotas)).Rows);

        Assert.True((await new MovementVoider(_db).VoidAsync<LocalGasto>(_admin, id, "Se registró dos veces")).Success);
        Assert.Equal(50000, (await _gastos.FondosAsync(_admin))[1].SaldoCents);
    }

    [Theory]
    [InlineData("", "10", "Escriba en qué se gastó.")]
    [InlineData("Luz", "", "Escriba el monto.")]
    [InlineData("Luz", "-5", "Escriba el monto en pesos, por ejemplo 250 o 250.50.")]
    public async Task Bad_expenses_are_explained(string concepto, string amount, string error)
        => Assert.Equal(error, (await _gastos.RegisterAsync(_admin, null, concepto, amount, _gastos.Today, null)).Error);

    [Fact]
    public async Task Comprobante_is_uploaded_after_the_server_accepts_the_expense()
    {
        var banos = (await _ingresos.CreateCategoriaAsync(_admin, "Baños", null)).Id!.Value;
        await _ingresos.RegisterAsync(_admin, banos, "500", _ingresos.Today, null);
        var id = (await _gastos.RegisterAsync(_admin, banos, "Cloro", "50", _gastos.Today, null)).Id!.Value;
        Assert.True((await _gastos.AttachComprobanteAsync(_admin, id, Ticket())).Success);

        var api = new FakeApi();
        var sync = new SyncService(_db, api, [], afterSync: [new ComprobanteUploader(_db, api)]);
        await sync.RunOnceAsync();

        Assert.Equal($"{id}.pdf", api.Comprobantes[id]);
        var gasto = Assert.Single((await _gastos.ListAsync(_admin)).Rows).Gasto;
        Assert.False(gasto.ComprobantePending);
        Assert.True(gasto.HasComprobante);
    }

    [Fact]
    public async Task Expenses_from_the_server_and_their_comprobante_download()
    {
        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new GastosChangeApplier()]);
        var id = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "gastos", id, "create", JsonDocument.Parse($$"""
            {"fondo_id":null,"concepto":"Recibo de luz","amount_cents":85000,"spent_on":"2026-10-03","has_comprobante":true,"recorded_by":"{{_admin.UserId}}"}
            """).RootElement.Clone(), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();

        var row = Assert.Single((await _gastos.ListAsync(_admin)).Rows);
        Assert.Equal("Cuotas del agua", row.Fondo);
        Assert.Equal(-85000, (await _gastos.FondosAsync(_admin))[0].SaldoCents);
        var path = await _gastos.ComprobanteFileAsync(api, id);
        Assert.EndsWith($"{id}.pdf", path);
    }

    [Theory]
    [InlineData("gonzalez")]
    [InlineData("GONZALEZ")]
    [InlineData("González")]
    public async Task Money_searches_find_gonzalez_without_accents_or_capitals(string search)
    {
        var banos = (await _ingresos.CreateCategoriaAsync(_admin, "Baños comunitarios", null)).Id!.Value;
        await _ingresos.RegisterAsync(_admin, banos, "500", _ingresos.Today, "Pagó la señora González");
        await _ingresos.RegisterAsync(_admin, banos, "100", _ingresos.Today, "Otro");
        await _gastos.RegisterAsync(_admin, banos, "Plomero González", "120", _gastos.Today, null);
        await _gastos.RegisterAsync(_admin, banos, "Jabón", "20", _gastos.Today, null);

        Assert.Single((await _ingresos.ListAsync(_admin, null, search)).Rows); // Dinero: entradas
        Assert.Single((await _gastos.ListAsync(_admin, null, search)).Rows);   // Dinero: salidas
    }
}
