using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

/// <summary>Cuota especial por titular, adelantos, ajustes de cobro y cobradores en el recibo.</summary>
public sealed class CobroComunidadTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly UserSession _cobrador;
    private readonly PadronDirectory _padron;
    private readonly CuotasDirectory _cuotas;
    private readonly CobranzaDirectory _cobranza;

    public CobroComunidadTests()
    {
        _cobrador = new UserSession(Guid.NewGuid(), "José", "j@x.mx", Panels.Cobrador, [Panels.Cobrador], _admin.CommunityId, "San Isidro", false);
        _padron = new PadronDirectory(_db, new CargoDebts(_db));
        _cuotas = new CuotasDirectory(_db);
        _cobranza = new CobranzaDirectory(_db, new FolioService(_db));
        using var db = _db.CreateDbContext();
        db.Settings.Add(new LocalSetting { Key = SettingKeys.ReceiptPrefix, Value = "E01" });
        db.Ajustes.Add(new LocalAjustes
        {
            Id = _admin.CommunityId!.Value, MultaCents = 5000, MesesAdelanto = 2, CuotaCents = 15000,
            CobradoresJson = "[\"José\",\"Rosa\"]",
            CuotasJson = $$"""[{"valid_from":"{{DateTime.Today.Year - 1}}-01-01","amount_cents":15000}]""",
        });
        db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private async Task<Guid> TitularAsync(string given, string address, string? especial = null)
        => (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, address, null, null, null, new HabitanteForm(given, "López", null, null), CuotaEspecial: especial))).Id!.Value;

    [Fact]
    public async Task Special_cuota_is_charged_each_month_instead_of_the_normal_one()
    {
        var normal = await TitularAsync("Ana", "Calle 1");
        var grande = await TitularAsync("Beto", "Calle 2", "300");
        Assert.Equal("Escriba la cuota especial en pesos (por ejemplo 300) o déjela vacía.",
            (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle 3", null, null, null, new HabitanteForm("Carla", "Díaz", null, null), CuotaEspecial: "mucho"))).Error);

        var today = DateTime.Today;
        Assert.Equal(2, (await _cuotas.PreviewAsync(_admin, today.Year, today.Month)).Missing);
        var assigned = await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150");
        Assert.Equal($"Se generaron 2 cargo(s) de {Months.Label(today.Year, today.Month)} por $450.00.", assigned.Notice);
        Assert.Equal(15000, (await _cobranza.CellsAsync(_admin, normal)).Single(c => !c.IsAdvance && c.Cargo.Month == today.Month).Cargo.AmountCents);
        Assert.Equal(30000, (await _cobranza.CellsAsync(_admin, grande)).Single(c => !c.IsAdvance && c.Cargo.Month == today.Month).Cargo.AmountCents);

        // Se puede quitar o cambiar al editar.
        await using var db = _db.CreateDbContext();
        var familia = await db.Familias.FindAsync(grande);
        Assert.True((await _padron.UpdateFamiliaAsync(_admin, grande, familia!.Name, familia.ViviendaId, familia.HeadId, "")).Success);
        await using var check = _db.CreateDbContext();
        Assert.Null((await check.Familias.FindAsync(grande))!.CuotaEspecialCents);
    }

    [Fact]
    public async Task Cobrador_collects_anyone_and_can_pay_months_ahead_up_to_the_limit()
    {
        var ana = await TitularAsync("Ana", "Calle 1");
        var beto = await TitularAsync("Beto", "Calle 2", "300");

        // Sin cuota generada todavía: el mes actual y 2 por adelantado aparecen para cobrarse.
        var cells = await _cobranza.CellsAsync(_cobrador, beto);
        Assert.Equal(3, cells.Count);
        Assert.All(cells, c => Assert.True(c.IsAdvance));
        Assert.All(cells, c => Assert.Equal(30000, c.Cargo.AmountCents));
        Assert.Equal(2, (await _cobranza.SearchAsync(_cobrador)).Total);

        var pay = await _cobranza.PayAsync(_cobrador, beto, [cells[1].Cargo.Id, cells[2].Cargo.Id]);
        Assert.True(pay.Success, pay.Error);
        Assert.Equal(60000, pay.Recibo!.TotalCents);
        Assert.Equal("José, Rosa", pay.Recibo.Cobradores);

        await using (var db = _db.CreateDbContext())
        {
            var payload = JsonDocument.Parse((await db.Outbox.SingleAsync(o => o.Entity == "pagos")).PayloadJson).RootElement;
            Assert.Equal(2, payload.GetProperty("advance").GetArrayLength());
            Assert.Equal("José, Rosa", payload.GetProperty("cobradores").GetString());
            // El cargo del adelanto se guardó con el mismo id que hará el servidor.
            Assert.Equal(2, await db.Cargos.CountAsync(c => c.FamiliaId == beto));
        }

        cells = await _cobranza.CellsAsync(_cobrador, beto);
        Assert.Equal([CellStatus.PorPagar, CellStatus.Pagado, CellStatus.Pagado], cells.Select(c => c.Status));
        Assert.Single((await _cobranza.CellsAsync(_cobrador, ana)).Where(c => c.Cargo.Month == DateTime.Today.Month));
    }

    [Fact]
    public async Task Admin_answers_how_to_collect_and_it_comes_back_from_the_server()
    {
        var directory = new AjustesDirectory(_db);
        Assert.Equal("Se cobra cada mes, del 1 al 10 de cada mes. Si no paga a tiempo, multa de $50.00. Se pueden adelantar hasta 2 periodos.",
            AjustesDirectory.Describe(await directory.GetAsync()));

        Assert.Equal("Marque al menos un día en que se recibe el pago.", (await directory.UpdateAsync(_admin, "150", 1, [], true, "50", 3)).Error);
        Assert.Equal("Escriba la cuota en pesos, por ejemplo 150.", (await directory.UpdateAsync(_admin, "mucho", 1, [5], true, "50", 3)).Error);
        Assert.Equal("Solo el administrador cambia cómo se cobra.", (await directory.UpdateAsync(_cobrador, "150", 1, [5], true, "50", 3)).Error);
        // Con los paquetes de fábrica (sin precio) no se guarda: el servidor lo rechazaría.
        Assert.StartsWith("Antes de guardar, complete los paquetes de casa (abajo): Ponga la cuota al mes de «Paquete 1».",
            (await directory.UpdateAsync(_admin, "280", 2, [20, 5], false, "80", 1)).Error);
        await using (var db = _db.CreateDbContext())
        {
            var a = await db.Set<LocalAjustes>().SingleAsync();
            a.Paquetes = [new Paquete("p1", "Paquete 1", 1, 28000), new Paquete("p2", "Paquete 2", 2, 40000)];
            await db.SaveChangesAsync();
        }
        Assert.True((await directory.UpdateAsync(_admin, "280", 2, [20, 5], false, "80", 1)).Success);

        var saved = await directory.GetAsync();
        Assert.Equal("Se cobra cada 2 meses, los días 5 y 20 de cada mes. Fuera de esos días no se cobra. Si no paga a tiempo, multa de $80.00. Se puede adelantar 1 periodo.",
            AjustesDirectory.Describe(saved));
        await using (var db = _db.CreateDbContext())
        {
            var payload = JsonDocument.Parse((await db.Outbox.SingleAsync(o => o.Entity == "ajustes")).PayloadJson).RootElement;
            Assert.Equal(28000, payload.GetProperty("cuota_cents").GetInt64());
            Assert.Equal(2, payload.GetProperty("periodicidad_meses").GetInt32());
            Assert.Equal([5, 20], payload.GetProperty("dias_pago").EnumerateArray().Select(d => d.GetInt32()));
            Assert.False(payload.GetProperty("cobro_fuera_de_dias").GetBoolean());
        }
        Assert.False(AjustesDirectory.Today(saved, new DateTime(2026, 10, 6)).IsPayDay);
        Assert.Equal("Hoy no es día de cobro (se cobra los días 5 y 20 de cada mes). No se pueden recibir pagos hoy.", AjustesDirectory.Today(saved, new DateTime(2026, 10, 6)).Text);
        Assert.True(AjustesDirectory.Today(saved, new DateTime(2026, 10, 20)).IsPayDay);

        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new AjustesChangeApplier()]);
        api.ServerChanges.Add(new ServerChange(1, "ajustes", _admin.CommunityId!.Value, "update", JsonDocument.Parse("""
            {"name":"San Isidro","cuota_cents":20000,"periodicidad_meses":1,"dias_pago":[1,2,3],"cobro_fuera_de_dias":true,"multa_cents":0,"meses_adelanto":1,"cobradores":["Rosa"],"cuotas":[{"valid_from":"2026-01-01","amount_cents":20000}]}
            """).RootElement.Clone(), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();

        var ajustes = await directory.GetAsync();
        Assert.Equal("Se cobra cada mes, del 1 al 3 de cada mes. Sin multa por atraso. Se puede adelantar 1 periodo.", AjustesDirectory.Describe(ajustes));
        Assert.Equal(["Rosa"], ajustes.Cobradores);
        Assert.Equal(20000, AjustesDirectory.CuotaFor(ajustes, 2026, 10));
    }

    [Theory]
    [InlineData(2026, 10, 1, "octubre 2026", "Oct 2026")]
    [InlineData(2026, 11, 2, "noviembre–diciembre 2026", "Nov–Dic 2026")]
    [InlineData(2026, 1, 12, "enero–diciembre 2026", "Ene–Dic 2026")]
    public void Period_labels(int year, int month, int meses, string label, string shortLabel)
    {
        Assert.Equal(label, Calendario.Label(year, month, meses));
        Assert.Equal(shortLabel, Calendario.Short(year, month, meses));
    }

    [Fact]
    public void Period_starts_and_pay_days()
    {
        Assert.Equal(9, Calendario.Inicio(10, 2));
        Assert.Equal(7, Calendario.Inicio(9, 3));
        Assert.True(Calendario.EsDiaDePago([30, 31], new DateTime(2026, 11, 30)));
        Assert.False(Calendario.EsDiaDePago([5], new DateTime(2026, 11, 6)));
        Assert.Equal("el día 15", Calendario.DescribeDias([15]));
    }
}
