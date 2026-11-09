using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Tests;

public sealed class CobranzaDirectoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly CobranzaDirectory _cobranza;
    private readonly PadronDirectory _padron;
    private readonly CuotasDirectory _cuotas;
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana Admin", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly UserSession _cobrador;
    private Guid _ana;
    private Guid _beto;

    public CobranzaDirectoryTests()
    {
        _cobranza = new CobranzaDirectory(_db, new FolioService(_db));
        _padron = new PadronDirectory(_db, new CargoDebts(_db));
        _cuotas = new CuotasDirectory(_db);
        _cobrador = new UserSession(Guid.NewGuid(), "José Cobrador", "j@x.mx", Panels.Cobrador, [Panels.Cobrador], _admin.CommunityId, "San Isidro", false);
        using var db = _db.CreateDbContext();
        db.Users.Add(new LocalUser { Id = _cobrador.UserId, Name = _cobrador.Name, Email = _cobrador.Email, Role = Panels.Cobrador, IsActive = true });
        db.Settings.Add(new LocalSetting { Key = SettingKeys.ReceiptPrefix, Value = "E01" });
        db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private async Task SeedAsync()
    {
        _ana = (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle 1", null, null, "Familia Ana", new HabitanteForm("Ana", "López", null, "4151112233")))).Id!.Value;
        _beto = (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle 2", null, null, "Familia Beto", new HabitanteForm("Beto", "Ruiz", null, null)))).Id!.Value;
        var today = DateTime.Today;
        var previous = today.AddMonths(-1);
        Assert.True((await _cuotas.AssignMonthAsync(_admin, previous.Year, previous.Month, "150")).Success);
        Assert.True((await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150")).Success);
        Assert.True((await _cuotas.CreateMultasAsync(_admin, [_ana], "No asistió a la faena", "100", today.Year, today.Month)).Success);
    }

    [Fact]
    public async Task A_shared_house_appears_once_is_found_by_any_member_and_pays_the_full_package()
    {
        await using (var db = _db.CreateDbContext())
        {
            db.Add(new Sinagua.Core.Comunidad.LocalAjustes
            {
                Id = _admin.CommunityId!.Value,
                Paquetes = [new("p1", "Paquete 1", 1, 15000), new("p2", "Paquete 2", 2, 25000)],
            });
            await db.SaveChangesAsync();
        }
        var registro = await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle del Pozo 3", null, null, null,
            new HabitanteForm("Ana", "Álvarez", null, null), PaqueteId: "p2", OtrosTitulares: [new HabitanteForm("Rosa", "Peña", null, null)]));
        Assert.True(registro.Success, registro.Error);
        var rosa = (await _padron.ListFamiliasAsync(_admin, "peña")).Rows.Single().Familia.Id;
        Assert.True((await _padron.CreateHabitanteAsync(_admin, rosa, new HabitanteForm("Luis", "González", null, null))).Success);
        var today = DateTime.Today;
        Assert.True((await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150")).Success);

        // Una sola fila para la casa, con la cuota completa del paquete.
        var all = (await _cobranza.SearchAsync(_admin)).Rows;
        var casa = Assert.Single(all);
        Assert.Equal(25000, casa.Familia.OwedCents);
        Assert.NotNull(casa.Comparten);

        foreach (var search in new[] { "gonzalez", "GONZALEZ", "González", "luis" })
        {
            var row = Assert.Single((await _cobranza.SearchAsync(_admin, search)).Rows);
            Assert.Equal(casa.Familia.Id, row.Familia.Id);
            Assert.Equal("Luis González", row.Coincide);
            Assert.Equal(25000, row.Familia.OwedCents);
        }
        Assert.Empty((await _cobranza.SearchAsync(_admin, "pena")).Rows);
        Assert.Equal(casa.Familia.Id, Assert.Single((await _cobranza.SearchAsync(_admin, "peña")).Rows).Familia.Id);
        Assert.Equal(casa.Familia.Id, Assert.Single((await _cobranza.SearchAsync(_admin, "alvarez")).Rows).Familia.Id);

        // Se paga completo (no por persona): la única celda vale lo del paquete.
        var cell = Assert.Single((await _cobranza.CellsAsync(_admin, casa.Familia.Id)).Where(c => !c.IsAdvance));
        var paid = await _cobranza.PayAsync(_admin, casa.Familia.Id, [cell.Cargo.Id]);
        Assert.True(paid.Success, paid.Error);
        Assert.Equal(25000, paid.Recibo!.TotalCents);
    }

    [Fact]
    public async Task Martin_with_paquete_2_owes_the_package_price_not_the_general_cuota()
    {
        // Como lo dejó abis: Paquete 1 $50, Paquete 2 $100, Paquete 3 $150; la cuota general queda en $50.
        await using (var db = _db.CreateDbContext())
        {
            db.Add(new Sinagua.Core.Comunidad.LocalAjustes
            {
                Id = _admin.CommunityId!.Value, CuotaCents = 5000, MesesAdelanto = 2,
                CuotasJson = "[{\"valid_from\":\"2026-01-01\",\"amount_cents\":5000}]",
                Paquetes = [new("p1", "Paquete 1", 1, 5000), new("p2", "Paquete 2", 2, 10000), new("p3", "Paquete 3", 3, 15000)],
            });
            await db.SaveChangesAsync();
        }
        var martin = (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Privada de San Miguelito", "Atotonilco", null, null,
            new HabitanteForm("Martín", "Ramírez", "Méndez", "4151111737"), PaqueteId: "p2"))).Id!.Value;
        await _padron.CreateHabitanteAsync(_admin, martin, new HabitanteForm("Gabriel", "Aparicio", null, null));

        // Sin mes generado todavía: el mes actual y los adelantos salen con el precio del Paquete 2.
        var cells = await _cobranza.CellsAsync(_admin, martin);
        Assert.NotEmpty(cells);
        Assert.All(cells, c => Assert.Equal(10000, c.Cargo.AmountCents));
        var paid = await _cobranza.PayAsync(_admin, martin, [cells[0].Cargo.Id]);
        Assert.True(paid.Success, paid.Error);
        Assert.Equal(10000, paid.Recibo!.TotalCents);
    }

    [Fact]
    public async Task Grid_shows_months_and_multas_and_payment_creates_a_receipt_with_folio()
    {
        await SeedAsync();
        // Los meses por adelantado aparecen aparte (IsAdvance); aquí se revisa lo ya cargado.
        var cells = (await _cobranza.CellsAsync(_admin, _ana)).Where(c => !c.IsAdvance).ToList();
        Assert.Equal(3, cells.Count);
        Assert.All(cells, c => Assert.Equal(CellStatus.PorPagar, c.Status));
        Assert.StartsWith("Multa · ", cells[2].ShortLabel);
        Assert.StartsWith("Multa: No asistió a la faena (", cells[2].Label);

        var result = await _cobranza.PayAsync(_admin, _ana, [cells[0].Cargo.Id, cells[2].Cargo.Id]);
        Assert.True(result.Success, result.Error);
        var recibo = result.Recibo!;
        Assert.Equal("E01-000001", recibo.Folio);
        Assert.Equal(25000, recibo.TotalCents);
        Assert.Equal("Familia Ana", recibo.Familia);
        Assert.Equal("Ana López", recibo.Titular);
        Assert.Equal(2, recibo.Lines.Count);
        Assert.Equal(RowState.Pending, recibo.State);

        cells = (await _cobranza.CellsAsync(_admin, _ana)).Where(c => !c.IsAdvance).ToList();
        Assert.Equal([CellStatus.Pagado, CellStatus.PorPagar, CellStatus.Pagado], cells.Select(c => c.Status));
        Assert.Equal("E01-000001", cells[0].Folio);

        // El pago viaja con su detalle y cada cargo completo.
        await using (var db = _db.CreateDbContext())
        {
            var payload = JsonDocument.Parse((await db.Outbox.SingleAsync(o => o.Entity == "pagos")).PayloadJson).RootElement;
            Assert.Equal("E01-000001", payload.GetProperty("folio").GetString());
            Assert.Equal(2, payload.GetProperty("lines").GetArrayLength());
            Assert.Equal(15000, payload.GetProperty("lines")[0].GetProperty("amount_cents").GetInt64());
            Assert.False(payload.TryGetProperty("lines_json", out _));
        }

        // No se cobra dos veces.
        Assert.StartsWith("Cuota de ", (await _cobranza.PayAsync(_admin, _ana, [cells[0].Cargo.Id])).Error);
        Assert.Equal("Marque al menos un mes o multa para cobrar.", (await _cobranza.PayAsync(_admin, _ana, [])).Error);
        Assert.Equal("Los cargos elegidos no son de esta familia.", (await _cobranza.PayAsync(_admin, _beto, [cells[1].Cargo.Id])).Error);

        // El adeudo baja.
        var rows = (await _cobranza.SearchAsync(_admin)).Rows;
        Assert.Equal(15000, rows.Single(r => r.Familia.Id == _ana).Familia.OwedCents);
        Assert.Equal(30000, rows.Single(r => r.Familia.Id == _beto).Familia.OwedCents);
        Assert.Single((await _cobranza.SearchAsync(_admin, "calle 2")).Rows);
    }

    [Fact]
    public async Task Cobrador_collects_anyone_and_voiding_reopens_cells()
    {
        await SeedAsync();
        await using (var db = _db.CreateDbContext())
        {
            var vivienda = (await db.Familias.FindAsync(_ana))!.ViviendaId;
            db.Asignaciones.Add(new LocalAsignacion { CobradorId = _cobrador.UserId, ViviendaId = vivienda, StartsOn = "2026-10-01" });
            await db.SaveChangesAsync();
        }

        // El cobrador ve a todos los titulares (la gente va con él a pagar).
        Assert.Equal(2, (await _cobranza.SearchAsync(_cobrador)).Total);
        Assert.NotEmpty(await _cobranza.CellsAsync(_cobrador, _beto));
        var cells = (await _cobranza.CellsAsync(_cobrador, _ana)).Where(c => !c.IsAdvance).ToList();
        var pay = await _cobranza.PayAsync(_cobrador, _ana, [.. cells.Select(c => c.Cargo.Id)]);
        Assert.Equal("José Cobrador", pay.Recibo!.Cobrador);
        Assert.Single((await _cobranza.ListRecibosAsync(_cobrador)).Rows);

        var voided = await new MovementVoider(_db).VoidAsync<LocalPago>(_admin, pay.Recibo.PagoId, "Billete falso");
        Assert.True(voided.Success, voided.Error);
        Assert.All((await _cobranza.CellsAsync(_admin, _ana)).Where(c => !c.IsAdvance), c => Assert.Equal(CellStatus.PorPagar, c.Status));
        Assert.True((await _cobranza.ListRecibosAsync(_admin)).Rows.Single().IsVoided);
    }

    [Fact]
    public async Task Without_folio_prefix_the_device_cannot_collect()
    {
        await SeedAsync();
        await using (var db = _db.CreateDbContext())
        {
            db.Settings.Remove((await db.Settings.FindAsync(SettingKeys.ReceiptPrefix))!);
            await db.SaveChangesAsync();
        }
        var cells = await _cobranza.CellsAsync(_admin, _ana);

        Assert.Equal("Este equipo todavía no tiene folios: conéctese a internet una vez y sincronice.", (await _cobranza.PayAsync(_admin, _ana, [cells[0].Cargo.Id])).Error);
    }

    [Fact]
    public async Task Server_payment_marks_cells_paid_and_debt_drops()
    {
        await SeedAsync();
        var cells = await _cobranza.CellsAsync(_admin, _beto);
        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new PagosChangeApplier()]);
        var pago = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "pagos", pago, "create", JsonDocument.Parse($$"""
            {"id":"{{pago}}","familia_id":"{{_beto}}","vivienda_id":"{{Guid.NewGuid()}}","cobrador_id":"{{_cobrador.UserId}}","cobrador_name":"José Cobrador",
             "folio":"E02-000007","total_cents":15000,"paid_at":"2026-10-06T10:00:00+00:00","lines":[{"cargo_id":"{{cells[0].Cargo.Id}}","amount_cents":15000}],"voided_at":null}
            """).RootElement.Clone(), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();

        cells = await _cobranza.CellsAsync(_admin, _beto);
        Assert.Equal(CellStatus.Pagado, cells[0].Status);
        Assert.Equal("E02-000007", cells[0].Folio);
        Assert.Equal(15000, await new CargoDebts(_db).OwedByFamiliaAsync(_beto));
    }

    [Fact]
    public void Payment_log_reads_as_a_sentence()
    {
        var entry = new Audit.AuditEntry
        {
            Id = 1, Action = "pago.created", UserName = "José", CreatedAt = "2026-10-06T10:00:00Z", Label = "", Category = "cobranza",
            DataJson = """{"folio":"E01-000001","familia":"Familia Ana","total_cents":25000,"conceptos":["Cuota de septiembre 2026","Multa: Faena (octubre 2026)"]}""",
        };
        var d = Audit.AuditDescriber.Describe(entry);
        Assert.Equal("José cobró $250.00 a la familia Familia Ana con el folio E01-000001.", d.Sentence);
        Assert.Contains("Pagó: Cuota de septiembre 2026, Multa: Faena (octubre 2026).", d.Notes);
    }

    [Theory]
    [InlineData("gonzalez")]
    [InlineData("GONZALEZ")]
    [InlineData("González")]
    public async Task Every_search_finds_gonzalez_without_accents_or_capitals(string search)
    {
        var id = (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle Juárez 5", null, null, null,
            new HabitanteForm("Marta", "González", null, null)))).Id!.Value;
        await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle 9", null, null, null, new HabitanteForm("Beto", "Ruiz", null, null)));
        var today = DateTime.Today;
        Assert.True((await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150")).Success);
        Assert.True((await _cuotas.CreateMultasAsync(_admin, [id], "No asistió", "100", today.Year, today.Month)).Success);
        var cell = (await _cobranza.CellsAsync(_admin, id)).First(c => !c.IsAdvance);
        Assert.True((await _cobranza.PayAsync(_admin, id, [cell.Cargo.Id])).Success);

        Assert.Single((await _padron.ListFamiliasAsync(_admin, search)).Rows);    // Registro: familias
        Assert.Single((await _padron.ListHabitantesAsync(_admin, search)).Rows);  // Registro: habitantes
        Assert.Single((await _padron.ListViviendasAsync(_admin, search)).Rows);   // Registro: viviendas
        Assert.Single((await _cobranza.SearchAsync(_admin, search)).Rows);        // Cobranza: cobrar
        Assert.Single((await _cobranza.ListRecibosAsync(_admin, search)).Rows);   // Cobranza: recibos
        Assert.Single((await _cuotas.ListMultasAsync(_admin, search)).Rows);      // Multas
        Assert.Single(await new AsignacionesDirectory(_db).ViviendasAsync(_admin, search)); // Cobradores: casas
    }
}
