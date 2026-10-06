using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

public sealed class CuotasDirectoryTests : IDisposable
{
    private static readonly Guid Community = Guid.Parse("11111111-2222-4333-8444-555555555555");

    private readonly TestDb _db = new();
    private readonly CuotasDirectory _cuotas;
    private readonly PadronDirectory _padron;
    private readonly UserSession _admin = new(Guid.NewGuid(), "Ana", "a@x.mx", Panels.Admin, [Panels.Admin], Community, "San Isidro", false);

    public CuotasDirectoryTests()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        _cuotas = new CuotasDirectory(_db, time);
        _padron = new PadronDirectory(_db, new CargoDebts(_db));
    }

    public void Dispose() => _db.Dispose();

    private async Task<Guid> FamilyAsync(string given, string address)
        => (await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, address, null, null, null, new HabitanteForm(given, "López", null, null)))).Id!.Value;

    private async Task<List<OutboxMessage>> OutboxAsync(string entity)
    {
        await using var db = _db.CreateDbContext();
        return await db.Outbox.Where(o => o.Entity == entity).OrderBy(o => o.Sequence).ToListAsync();
    }

    [Fact]
    public void Ids_are_the_same_the_server_computes()
    {
        // Valores calculados con CuotasService::periodoId / cargoId en el servidor (ramsey/uuid v5).
        Assert.Equal(Guid.Parse("18d315b5-3884-5f33-8f37-be23e97df45a"), CuotaIds.V5(Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "prueba"));
        var periodo = CuotaIds.Periodo(Community, 2026, 10);
        Assert.Equal(Guid.Parse("78fc67b0-f8ae-569c-ab82-6b4c8ef57d75"), periodo);
        Assert.Equal(Guid.Parse("b8bf028a-019f-541b-9178-5946edfb24c2"), CuotaIds.Cargo(periodo, Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")));
    }

    [Theory]
    [InlineData("150", 15000L)]
    [InlineData("$1,500.50", 150050L)]
    [InlineData(" 99.9 ", 9990L)]
    [InlineData("12.345", null)]
    [InlineData("cien", null)]
    public void Money_is_parsed_in_pesos(string text, long? cents)
        => Assert.Equal(cents, CuotasDirectory.ParseMoney(text));

    [Fact]
    public async Task Current_cuota_and_validation()
    {
        Assert.True((await _cuotas.CreateCuotaAsync(_admin, "100", 2026, 1, null)).Success);
        Assert.True((await _cuotas.CreateCuotaAsync(_admin, "150", 2026, 9, " Acuerdo de asamblea ")).Success);
        Assert.True((await _cuotas.CreateCuotaAsync(_admin, "180", 2027, 1, null)).Success);

        var rows = await _cuotas.ListCuotasAsync(_admin);
        Assert.Equal([18000L, 15000L, 10000L], rows.Select(r => r.Cuota.AmountCents));
        Assert.Equal([false, true, false], rows.Select(r => r.IsCurrent));
        Assert.True(rows[0].IsFuture);
        Assert.Equal("Acuerdo de asamblea", rows[1].Cuota.Note);

        Assert.Equal("Ya hay una cuota que empieza en septiembre 2026.", (await _cuotas.CreateCuotaAsync(_admin, "200", 2026, 9, null)).Error);
        Assert.Equal("El monto debe ser mayor a cero.", (await _cuotas.CreateCuotaAsync(_admin, "0", 2026, 12, null)).Error);
        Assert.Equal("Escriba el monto en pesos, por ejemplo 150 o 150.50.", (await _cuotas.CreateCuotaAsync(_admin, "mucho", 2026, 12, null)).Error);

        var payload = JsonDocument.Parse((await OutboxAsync("cuotas"))[1].PayloadJson).RootElement;
        Assert.Equal(15000, payload.GetProperty("amount_cents").GetInt64());
        Assert.Equal("2026-09-01", payload.GetProperty("valid_from").GetString());
    }

    [Fact]
    public async Task Generating_a_month_charges_active_families_once_with_server_ids()
    {
        await _cuotas.CreateCuotaAsync(_admin, "150", 2026, 9, null);
        var ana = await FamilyAsync("Ana", "Calle 1");
        await FamilyAsync("Beto", "Calle 2");
        var baja = await FamilyAsync("Carla", "Calle 3");
        await _padron.DeactivateAsync(_admin, LocalFamilia.Entity, baja, null);

        var preview = await _cuotas.PreviewAsync(_admin, 2026, 10);
        Assert.Equal(15000, preview.Cuota!.AmountCents);
        Assert.Equal(2, preview.Missing);
        Assert.Equal(30000, preview.TotalCents);
        Assert.True(preview.CanGenerate);

        var result = await _cuotas.GenerateAsync(_admin, 2026, 10);
        Assert.True(result.Success, result.Error);
        Assert.Equal("Se generaron 2 cargo(s) de octubre 2026 por $300.00.", result.Notice);
        Assert.Equal(CuotaIds.Periodo(Community, 2026, 10), result.Id);

        // Una sola mutación, del mes: los cargos los crea también el servidor.
        var outbox = await OutboxAsync("periodos");
        var message = Assert.Single(outbox);
        Assert.Equal(SyncOp.Create, message.Op);
        Assert.Empty(await OutboxAsync("cargos"));
        var cargos = await _cuotas.ListCargosAsync(_admin, result.Id!.Value);
        Assert.All(cargos.Rows, r => Assert.Equal("López", r.FamiliaName));
        Assert.Equal(2, cargos.Total);
        Assert.Contains(cargos.Rows, r => r.Cargo.Id == CuotaIds.Cargo(result.Id.Value, ana));

        Assert.Equal("Todas las familias activas ya tienen su cargo de octubre 2026.", (await _cuotas.GenerateAsync(_admin, 2026, 10)).Error);
        await FamilyAsync("Dora", "Calle 4");
        Assert.Equal("Se generaron 1 cargo(s) de octubre 2026 por $150.00.", (await _cuotas.GenerateAsync(_admin, 2026, 10)).Notice);
        Assert.Equal(SyncOp.Update, (await OutboxAsync("periodos"))[^1].Op);

        var periodo = Assert.Single((await _cuotas.ListPeriodosAsync(_admin)).Rows);
        Assert.Equal(3, periodo.Cargos);
        Assert.Equal(45000, periodo.TotalCents);
        Assert.Equal(RowState.Pending, periodo.State);
    }

    [Fact]
    public async Task No_cuota_or_far_month_is_refused()
    {
        await _cuotas.CreateCuotaAsync(_admin, "150", 2026, 9, null);
        await FamilyAsync("Ana", "Calle 1");

        Assert.Equal("No hay una cuota vigente para agosto 2026. Registre primero la cuota.", (await _cuotas.GenerateAsync(_admin, 2026, 8)).Error);
        Assert.Equal("Elija un mes válido (hasta 12 meses adelante).", (await _cuotas.GenerateAsync(_admin, 2027, 11)).Error);
        Assert.True((await _cuotas.GenerateAsync(_admin, 2027, 10)).Success);
    }

    [Fact]
    public async Task Used_cuota_keeps_its_amount_and_cargos_count_as_debt_until_voided()
    {
        var cuota = (await _cuotas.CreateCuotaAsync(_admin, "150", 2026, 9, null)).Id!.Value;
        var ana = await FamilyAsync("Ana", "Calle 1");
        var periodo = (await _cuotas.GenerateAsync(_admin, 2026, 10)).Id!.Value;

        Assert.StartsWith("Ya se generaron cargos con esta cuota.", (await _cuotas.UpdateCuotaAsync(_admin, cuota, "200", 2026, 9, null)).Error);
        Assert.True((await _cuotas.UpdateCuotaAsync(_admin, cuota, "150", 2026, 9, "Nota nueva")).Success);

        var baja = await _padron.DeactivateAsync(_admin, LocalFamilia.Entity, ana, null);
        Assert.Equal("La familia López tiene un adeudo de $150.00. ¿Darla de baja de todos modos?", baja.ConfirmationMessage);

        var voided = await new MovementVoider(_db).VoidAsync<LocalCargo>(_admin, CuotaIds.Cargo(periodo, ana), "Se generó por error");
        Assert.True(voided.Success, voided.Error);
        Assert.Equal(SyncOp.Void, (await OutboxAsync("cargos")).Single().Op);
        Assert.True((await _padron.DeactivateAsync(_admin, LocalFamilia.Entity, ana, null)).Success);
        var row = Assert.Single((await _cuotas.ListPeriodosAsync(_admin)).Rows);
        Assert.Equal(1, row.Voided);
        Assert.Equal(0, row.TotalCents);
    }

    [Fact]
    public async Task Server_changes_replace_local_cargos()
    {
        await _cuotas.CreateCuotaAsync(_admin, "150", 2026, 9, null);
        var ana = await FamilyAsync("Ana", "Calle 1");
        var beto = await FamilyAsync("Beto", "Calle 2");
        var periodo = (await _cuotas.GenerateAsync(_admin, 2026, 10)).Id!.Value;
        var anaCargo = CuotaIds.Cargo(periodo, ana);

        // El servidor solo hizo el de Ana (Beto ya estaba de baja allá) y luego lo anularon.
        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new PeriodosChangeApplier(), new CargosChangeApplier(), new CuotasChangeApplier()]);
        api.ServerChanges.Add(new ServerChange(1, "periodos", periodo, "create",
            Parse($$"""{"id":"{{periodo}}","year":2026,"month":10,"amount_cents":15000,"cargo_ids":["{{anaCargo}}"],"updated_at":"2026-10-15T12:00:00+00:00"}"""), DateTimeOffset.UtcNow));
        api.ServerChanges.Add(new ServerChange(2, "cargos", anaCargo, "void",
            Parse($$"""{"id":"{{anaCargo}}","periodo_id":"{{periodo}}","familia_id":"{{ana}}","year":2026,"month":10,"amount_cents":15000,"voided_at":"2026-10-15T13:00:00+00:00","void_reason":"Exenta"}"""), DateTimeOffset.UtcNow));
        await sync.RunOnceAsync();

        var cargos = await _cuotas.CargosForFamiliaAsync(ana);
        Assert.Equal("Exenta", Assert.Single(cargos).VoidReason);
        Assert.Empty(await _cuotas.CargosForFamiliaAsync(beto));
    }

    [Theory]
    [InlineData("cuota.created", """{"amount_cents":15000,"valid_from":"2026-11","note":null}""", "Ana registró la cuota de $150.00 al mes a partir de noviembre 2026.")]
    [InlineData("multa.created", """{"familia":"López Ruiz","description":"No asistió a la faena","amount_cents":10000,"month":"octubre 2026"}""", "Ana asignó una multa de $100.00 a la familia López Ruiz.")]
    [InlineData("periodo.generated", """{"month":"octubre 2026","familias":12,"amount_cents":15000,"total_cents":180000}""", "Ana generó los cargos de octubre 2026 por $1,800.00.")]
    public void Cuota_log_entries_read_as_sentences(string action, string data, string sentence)
    {
        var entry = new AuditEntry { Id = 1, Action = action, UserName = "Ana", DataJson = data, CreatedAt = "2026-10-03T10:00:00Z", Label = action, Category = "cuotas" };
        Assert.Equal(sentence, AuditDescriber.Describe(entry).Sentence);
    }

    [Fact]
    public void Cuota_change_shows_money_and_month()
    {
        var entry = new AuditEntry
        {
            Id = 1, Action = "cuota.updated", UserName = "Ana", CreatedAt = "2026-10-03T10:00:00Z", Label = "", Category = "cuotas",
            DataJson = """{"valid_from":"2026-12","changes":{"amount_cents":{"from":15000,"to":16000},"valid_from":{"from":"2026-11","to":"2026-12"}}}""",
        };
        var d = AuditDescriber.Describe(entry);
        Assert.Equal("Ana corrigió la cuota que aplica desde diciembre 2026.", d.Sentence);
        Assert.Contains(new AuditChange("Monto", "$150.00", "$160.00"), d.Changes);
        Assert.Contains(new AuditChange("Vigente desde", "noviembre 2026", "diciembre 2026"), d.Changes);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
