using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

public sealed class PadronDirectoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly PadronDirectory _padron;
    private readonly FakeDebts _debts = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Admin", "admin@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly UserSession _cobrador = new(Guid.NewGuid(), "Cobra", "cobra@x.mx", Panels.Cobrador, [Panels.Cobrador], Guid.NewGuid(), "San Isidro", false);

    public PadronDirectoryTests()
    {
        _padron = new PadronDirectory(_db, _debts);
    }

    public void Dispose() => _db.Dispose();

    private sealed class FakeDebts : IDebtLookup
    {
        public long Owed { get; set; }

        public Task<long> OwedByFamiliaAsync(Guid familiaId, CancellationToken ct = default) => Task.FromResult(Owed);

        public Task<long> OwedByViviendaAsync(Guid viviendaId, CancellationToken ct = default) => Task.FromResult(Owed);
    }

    private static FamilyRegistration Family(string address = "Calle Hidalgo 10", string? neighborhood = "Barrio Alto",
        string given = "José", string paternal = "López", string? maternal = "Ruiz", string? phone = "415 123 4567", bool confirm = false, string? paquete = null)
        => new(null, address, neighborhood, null, null, new HabitanteForm(given, paternal, maternal, phone), confirm, PaqueteId: paquete);

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        await using var db = _db.CreateDbContext();
        return await db.Outbox.OrderBy(o => o.Sequence).ToListAsync();
    }

    private async Task<LocalFamilia> FamiliaAsync(Guid id)
    {
        await using var db = _db.CreateDbContext();
        return await db.Familias.SingleAsync(f => f.Id == id);
    }

    [Fact]
    public async Task Register_family_offline_queues_vivienda_familia_titular_and_head_in_order()
    {
        var result = await _padron.RegisterFamilyAsync(_admin, Family());

        Assert.True(result.Success, result.Error);
        var familia = await FamiliaAsync(result.Id!.Value);
        Assert.Equal("López Ruiz", familia.Name);
        Assert.NotNull(familia.HeadId);

        var outbox = await OutboxAsync();
        Assert.Equal(["viviendas:Create", "familias:Create", "habitantes:Create", "familias:Update"], outbox.Select(o => $"{o.Entity}:{o.Op}"));

        var titular = JsonDocument.Parse(outbox[2].PayloadJson).RootElement;
        Assert.Equal("4151234567", titular.GetProperty("phone").GetString());
        Assert.Equal("José López Ruiz", titular.GetProperty("name").GetString());
        Assert.Equal(familia.Id, titular.GetProperty("familia_id").GetGuid());
        var created = JsonDocument.Parse(outbox[1].PayloadJson).RootElement;
        Assert.Equal(JsonValueKind.Null, created.GetProperty("head_id").ValueKind);
        var head = JsonDocument.Parse(outbox[3].PayloadJson).RootElement;
        Assert.Equal(familia.HeadId, head.GetProperty("head_id").GetGuid());
        Assert.False(head.TryGetProperty("confirm_debt", out _));
        Assert.False(head.TryGetProperty("address_key", out _));
    }

    [Fact]
    public async Task Second_family_at_same_address_asks_and_then_shares_the_vivienda()
    {
        var first = await _padron.RegisterFamilyAsync(_admin, Family(paquete: "p2"));

        var again = await _padron.RegisterFamilyAsync(_admin, Family(" calle  HIDALGO #10 ", "barrio alto", "Rosa", "Martínez", null, null));
        Assert.False(again.Success);
        Assert.Equal(ConfirmationKind.SharedAddress, again.Confirmation);
        Assert.Equal("En Calle Hidalgo 10, Barrio Alto ya vive: López Ruiz. ¿Registrar otra familia en la misma casa?", again.ConfirmationMessage);
        Assert.Equal(again.ConfirmationMessage, await _padron.SharedAddressWarningAsync(null, "Calle Hidalgo 10", "Barrio Alto"));

        var confirmed = await _padron.RegisterFamilyAsync(_admin, Family(" calle  HIDALGO #10 ", "barrio alto", "Rosa", "Martínez", null, null, confirm: true));
        Assert.True(confirmed.Success, confirmed.Error);
        Assert.Equal((await FamiliaAsync(first.Id!.Value)).ViviendaId, (await FamiliaAsync(confirmed.Id!.Value)).ViviendaId);

        var viviendas = await _padron.ListViviendasAsync(_admin);
        Assert.Equal(["López Ruiz", "Martínez"], Assert.Single(viviendas.Rows).Familias);
    }

    [Theory]
    [InlineData("", "López", null, "El nombre es obligatorio.")]
    [InlineData("José", "", null, "El apellido paterno es obligatorio.")]
    [InlineData("José", "López", "12345", "El teléfono debe tener 10 dígitos (o déjelo vacío).")]
    public async Task Titular_is_validated_like_the_server(string given, string paternal, string? phone, string error)
    {
        var result = await _padron.RegisterFamilyAsync(_admin, Family(given: given, paternal: paternal, phone: phone));

        Assert.Equal(error, result.Error);
        Assert.Empty(await OutboxAsync());
    }

    [Fact]
    public async Task Search_ignores_accents_and_pages_by_twenty()
    {
        for (var i = 1; i <= 23; i++)
        {
            Assert.True((await _padron.RegisterFamilyAsync(_admin, Family($"Calle Juárez {i}", null, $"Persona{i}", "García", null, null))).Success);
        }
        await _padron.RegisterFamilyAsync(_admin, Family("Callejón Real 9", null, "Margarita", "Hernández", "Soto", null));

        var first = await _padron.ListFamiliasAsync(_admin);
        Assert.Equal(20, first.Rows.Count);
        Assert.Equal(24, first.Total);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(4, (await _padron.ListFamiliasAsync(_admin, page: 2)).Rows.Count);

        // Sin acentos encuentra por titular, por apellido de familia y por domicilio.
        var margarita = Assert.Single((await _padron.ListFamiliasAsync(_admin, "margarita hernandez")).Rows);
        Assert.Equal("Margarita Hernández Soto", margarita.HeadName);
        Assert.Equal("Callejón Real 9", margarita.ViviendaLabel);
        Assert.Equal(1, margarita.Members);
        Assert.Equal(RowState.Pending, margarita.State);
        Assert.Single((await _padron.ListFamiliasAsync(_admin, "callejon")).Rows);
        Assert.Equal(5, (await _padron.ListViviendasAsync(_admin, "juarez 2")).Total);
        Assert.Equal(0, (await _padron.ListHabitantesAsync(_admin, "nadie")).Total);
    }

    [Theory]
    [InlineData("jose lopez", true)]
    [InlineData("LÓPEZ JOSÉ", true)]
    [InlineData("jos lop", true)]
    [InlineData("hidalgo 1", true)]
    [InlineData("hidalgo 2", false)]
    [InlineData("ruiz maria", false)]
    [InlineData("", true)]
    public void Search_ignores_case_accents_and_word_order(string search, bool found)
    {
        Assert.Equal(found, PadronDirectory.SearchMatches(search, "José López Ruiz · Calle Hidalgo 12"));
    }

    [Theory]
    [InlineData("gonzalez", "González Peña", true)]
    [InlineData("GONZALEZ", "González Peña", true)]
    [InlineData("González", "gonzalez", true)]
    [InlineData("peña", "González Peña", true)]
    [InlineData("PEÑA", "González Peña", true)]
    [InlineData("pena", "González Peña", false)]
    [InlineData("peña", "Pena", false)]
    public void Search_treats_gonzalez_the_same_but_keeps_the_enie(string search, string text, bool found)
    {
        Assert.Equal(found, PadronDirectory.SearchMatches(search, text));
    }

    [Fact]
    public async Task Members_can_be_added_moved_and_made_titular()
    {
        var lopez = (await _padron.RegisterFamilyAsync(_admin, Family())).Id!.Value;
        var familia = await FamiliaAsync(lopez);

        var ana = await _padron.CreateHabitanteAsync(_admin, lopez, new HabitanteForm("Ana", "López", null, ""));
        Assert.True(ana.Success, ana.Error);
        var updated = await _padron.UpdateFamiliaAsync(_admin, lopez, "Familia López", familia.ViviendaId, ana.Id);
        Assert.True(updated.Success, updated.Error);
        Assert.Equal(ana.Id, (await FamiliaAsync(lopez)).HeadId);

        // Al pasar a la titular a otra familia, la suya se queda sin titular.
        var otra = (await _padron.RegisterFamilyAsync(_admin, Family("Calle Morelos 4", null, "Pedro", "Soto"))).Id!.Value;
        var moved = await _padron.UpdateHabitanteAsync(_admin, ana.Id!.Value, otra, new HabitanteForm("Ana", "López", null, null));
        Assert.True(moved.Success, moved.Error);
        Assert.Equal("La familia Familia López se quedó sin titular; elija uno nuevo.", moved.Notice);
        Assert.Null((await FamiliaAsync(lopez)).HeadId);

        // Solo un integrante activo de la familia puede ser titular.
        var wrong = await _padron.UpdateFamiliaAsync(_admin, lopez, "Familia López", familia.ViviendaId, ana.Id);
        Assert.Equal("El titular debe ser un integrante activo de la familia.", wrong.Error);
        Assert.Equal(2, (await _padron.MembersAsync(otra)).Count);
    }

    [Fact]
    public async Task Deactivating_vivienda_cascades_locally_and_reactivation_brings_them_back()
    {
        var familiaId = (await _padron.RegisterFamilyAsync(_admin, Family())).Id!.Value;
        var familia = await FamiliaAsync(familiaId);
        await _padron.CreateHabitanteAsync(_admin, familiaId, new HabitanteForm("Ana", "López", null, null));
        var before = (await OutboxAsync()).Count;

        var result = await _padron.DeactivateAsync(_admin, LocalVivienda.Entity, familia.ViviendaId, "  Se mudaron  ");
        Assert.True(result.Success, result.Error);
        Assert.Equal("También se dieron de baja 1 familia(s) de esta vivienda. También se dieron de baja 2 integrante(s).", result.Notice);

        // Solo se encola la vivienda: el servidor repite la cascada y la publica.
        var outbox = await OutboxAsync();
        Assert.Equal(before + 1, outbox.Count);
        var payload = JsonDocument.Parse(outbox[^1].PayloadJson).RootElement;
        Assert.False(payload.GetProperty("is_active").GetBoolean());
        Assert.Equal("Se mudaron", payload.GetProperty("deactivation_reason").GetString());

        Assert.Equal(0, (await _padron.ListHabitantesAsync(_admin)).Total);
        var inactive = Assert.Single((await _padron.ListFamiliasAsync(_admin, status: PadronStatus.Inactive)).Rows);
        Assert.Equal(PadronDirectory.CascadeVivienda, inactive.Familia.DeactivationReason);
        Assert.Equal("La familia está dada de baja; reactívela antes de agregar integrantes.",
            (await _padron.CreateHabitanteAsync(_admin, familiaId, new HabitanteForm("X", "Y", null, null))).Error);

        Assert.True((await _padron.ActivateAsync(_admin, LocalVivienda.Entity, familia.ViviendaId)).Success);
        Assert.Equal(2, (await _padron.ListHabitantesAsync(_admin)).Total);
        Assert.Equal(1, (await _padron.ListFamiliasAsync(_admin)).Total);
    }

    [Fact]
    public async Task Debt_needs_confirmation_before_deactivating()
    {
        var familiaId = (await _padron.RegisterFamilyAsync(_admin, Family())).Id!.Value;
        _debts.Owed = 35000;

        var ask = await _padron.DeactivateAsync(_admin, LocalFamilia.Entity, familiaId, null);
        Assert.True(ask.NeedsConfirmation);
        Assert.Equal(ConfirmationKind.Debt, ask.Confirmation);
        Assert.Equal("La familia López Ruiz tiene un adeudo de $350.00. ¿Darla de baja de todos modos?", ask.ConfirmationMessage);
        Assert.True((await FamiliaAsync(familiaId)).IsActive);

        var done = await _padron.DeactivateAsync(_admin, LocalFamilia.Entity, familiaId, null, confirmDebt: true);
        Assert.True(done.Success, done.Error);
        Assert.StartsWith("Se dio de baja con un adeudo de $350.00", done.Notice);
        var payload = JsonDocument.Parse((await OutboxAsync())[^1].PayloadJson).RootElement;
        Assert.True(payload.GetProperty("confirm_debt").GetBoolean());
    }

    [Fact]
    public async Task Rejected_family_can_be_discarded_with_its_members()
    {
        var familiaId = (await _padron.RegisterFamilyAsync(_admin, Family())).Id!.Value;
        await using (var db = _db.CreateDbContext())
        {
            foreach (var m in db.Outbox)
            {
                m.Status = OutboxStatus.Rejected;
                m.RejectionMessage = "La vivienda está dada de baja.";
            }
            await db.SaveChangesAsync();
        }

        var row = Assert.Single((await _padron.ListFamiliasAsync(_admin)).Rows);
        Assert.Equal(RowState.Rejected, row.State);

        Assert.True((await _padron.DiscardRejectedAsync(_admin, LocalFamilia.Entity, familiaId)).Success);
        Assert.Equal(0, (await _padron.ListFamiliasAsync(_admin, status: PadronStatus.All)).Total);
        Assert.Equal(0, (await _padron.ListHabitantesAsync(_admin, status: PadronStatus.All)).Total);
    }

    [Fact]
    public async Task Cobrador_registers_and_edits_titulares_but_only_the_admin_deactivates()
    {
        var result = await _padron.RegisterFamilyAsync(_cobrador, Family());
        Assert.True(result.Success, result.Error);
        var id = result.Id!.Value;
        Assert.Single((await _padron.ListFamiliasAsync(_cobrador)).Rows);

        var familia = await FamiliaAsync(id);
        var edited = await _padron.UpdateFamiliaAsync(_cobrador, id, "Familia López", familia.ViviendaId, familia.HeadId);
        Assert.True(edited.Success, edited.Error);
        Assert.Equal("Familia López", (await FamiliaAsync(id)).Name);

        // La cuota especial y las bajas siguen siendo del administrador.
        var especial = await _padron.UpdateFamiliaAsync(_cobrador, id, "Familia López", familia.ViviendaId, familia.HeadId, "50");
        Assert.False(especial.Success);
        Assert.Null((await FamiliaAsync(id)).CuotaEspecialCents);
        Assert.False((await _padron.RegisterFamilyAsync(_cobrador, Family("Calle Morelos 4", null, "Pedro", "Soto") with { CuotaEspecial = "50" })).Success);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _padron.DeactivateAsync(_cobrador, LocalFamilia.Entity, id, null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _padron.ActivateAsync(_cobrador, LocalFamilia.Entity, id));
    }

    [Fact]
    public async Task Server_changes_are_applied_and_cleared_when_hidden()
    {
        var api = new FakeApi();
        var sync = new SyncService(_db, api, [new ViviendasChangeApplier(), new FamiliasChangeApplier(), new HabitantesChangeApplier()]);
        var vivienda = Guid.NewGuid();
        var familia = Guid.NewGuid();
        var titular = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "viviendas", vivienda, "create",
            Json($$"""{"id":"{{vivienda}}","address":"Calle del Pozo 3","neighborhood":"Centro","reference":null,"is_active":true,"updated_at":"2026-10-03T10:00:00+00:00"}"""), DateTimeOffset.UtcNow));
        api.ServerChanges.Add(new ServerChange(2, "familias", familia, "create",
            Json($$"""{"id":"{{familia}}","vivienda_id":"{{vivienda}}","name":"Pérez Gómez","head_id":"{{titular}}","is_active":true}"""), DateTimeOffset.UtcNow));
        api.ServerChanges.Add(new ServerChange(3, "habitantes", titular, "create",
            Json($$"""{"id":"{{titular}}","familia_id":"{{familia}}","name":"Juana Pérez Gómez","given_names":"Juana","paternal_surname":"Pérez","maternal_surname":"Gómez","phone":null,"is_active":false,"deactivation_reason":"Baja de la familia"}"""), DateTimeOffset.UtcNow));

        await sync.RunOnceAsync();

        var row = Assert.Single((await _padron.ListFamiliasAsync(_admin)).Rows);
        Assert.Equal("Juana Pérez Gómez", row.HeadName);
        Assert.Equal("Calle del Pozo 3, Centro", row.ViviendaLabel);
        Assert.Equal(0, row.Members);
        Assert.Equal(RowState.Synced, row.State);
        Assert.Contains("Calle del Pozo 3", await _padron.SharedAddressWarningAsync(null, "calle del pozo 3", "centro"));

        // Entra alguien que no gestiona el padrón: se borra la copia local.
        api.Scope = "hidden:familias,habitantes,viviendas";
        api.HiddenEntities.UnionWith(["familias", "habitantes", "viviendas"]);
        await sync.RunOnceAsync();
        await using var db = _db.CreateDbContext();
        Assert.Equal(0, await db.Familias.CountAsync());
        Assert.Equal(0, await db.Viviendas.CountAsync());
    }

    [Theory]
    [InlineData("familia.created", """{"name":"López Ruiz","address":"Calle Hidalgo 10"}""", "Ana registró a la familia López Ruiz en Calle Hidalgo 10.")]
    [InlineData("habitante.created", """{"name":"José López","familia":"López Ruiz"}""", "Ana registró a José López en la familia López Ruiz.")]
    [InlineData("vivienda.deactivated", """{"address":"Calle Hidalgo 10","reason":"Casa abandonada"}""", "Ana dio de baja la vivienda Calle Hidalgo 10.")]
    [InlineData("familia.activated", """{"name":"López Ruiz"}""", "Ana volvió a dar de alta a la familia López Ruiz.")]
    [InlineData("familia.pin_issued", """{"name":"López Ruiz","email":"lopez@correo.mx"}""", "Ana envió el PIN a la familia López Ruiz (lopez@correo.mx).")]
    [InlineData("familia.pin_resent", """{"name":"López Ruiz","email":"lopez@correo.mx"}""", "Ana envió un PIN nuevo a la familia López Ruiz (lopez@correo.mx).")]
    public void Padron_log_entries_read_as_plain_sentences(string action, string data, string sentence)
    {
        var entry = new AuditEntry { Id = 1, Action = action, UserName = "Ana", DataJson = data, CreatedAt = "2026-10-03T10:00:00Z", Label = action, Category = "padrón" };

        Assert.Equal(sentence, AuditDescriber.Describe(entry).Sentence);
    }

    [Fact]
    public void Family_change_lists_titular_and_domicilio_in_words()
    {
        var entry = new AuditEntry
        {
            Id = 1, Action = "familia.updated", UserName = "Ana", CreatedAt = "2026-10-03T10:00:00Z", Label = "", Category = "padrón",
            DataJson = """{"name":"López Ruiz","changes":{"head":{"from":"José López","to":"Ana López"},"vivienda":{"from":"Calle 1","to":"Calle 2"}}}""",
        };

        var description = AuditDescriber.Describe(entry);
        Assert.Equal("Ana cambió los datos de la familia López Ruiz.", description.Sentence);
        Assert.Contains(new AuditChange("Titular", "José López", "Ana López"), description.Changes);
        Assert.Contains(new AuditChange("Domicilio", "Calle 1", "Calle 2"), description.Changes);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
    // ---- Correo de la familia y su PIN para la app móvil ---------------------------------

    [Fact]
    public async Task Family_email_is_saved_and_travels_to_the_server_where_the_pin_is_sent()
    {
        var form = Family() with { Titular = new HabitanteForm("José", "López", "Ruiz", null, "  Jose.Lopez@Correo.MX ") };

        var result = await _padron.RegisterFamilyAsync(_admin, form);

        Assert.True(result.Success, result.Error);
        Assert.Equal("jose.lopez@correo.mx", (await FamiliaAsync(result.Id!.Value)).Email);
        var outbox = await OutboxAsync();
        var created = JsonDocument.Parse(outbox[1].PayloadJson).RootElement;
        Assert.Equal("jose.lopez@correo.mx", created.GetProperty("email").GetString());
        // Lo que dice el servidor del PIN y la orden de reenviarlo no viajan en un alta normal.
        Assert.False(created.TryGetProperty("pin_sent_at", out _));
        Assert.False(created.TryGetProperty("resend_pin", out _));
    }

    [Fact]
    public async Task Each_family_in_the_house_keeps_its_own_email()
    {
        var form = Family(paquete: "p2") with
        {
            Titular = new HabitanteForm("Ana", "Álvarez", null, null, "ana@correo.mx"),
            OtrosTitulares = [new HabitanteForm("Luis", "González", null, null, "luis@correo.mx")],
        };

        Assert.True((await _padron.RegisterFamilyAsync(_admin, form)).Success);

        await using var db = _db.CreateDbContext();
        Assert.Equal(["ana@correo.mx", "luis@correo.mx"], await db.Familias.OrderBy(f => f.Email).Select(f => f.Email).ToListAsync());
    }

    [Fact]
    public async Task Wrong_email_is_rejected_before_saving()
    {
        var bad = await _padron.RegisterFamilyAsync(_admin, Family() with { Titular = new HabitanteForm("José", "López", null, null, "jose@correo") });
        Assert.False(bad.Success);
        Assert.Equal("Escriba un correo válido, por ejemplo familia@gmail.com.", bad.Error);

        var otro = await _padron.RegisterFamilyAsync(_admin, Family(paquete: "p2") with
        {
            Titular = new HabitanteForm("Ana", "Álvarez", null, null, "ana@correo.mx"),
            OtrosTitulares = [new HabitanteForm("Luis", "González", null, null, "no es correo")],
        });
        Assert.Equal("Titular 2: Escriba un correo válido, por ejemplo familia@gmail.com.", otro.Error);
        Assert.Empty(await OutboxAsync());
    }

    [Fact]
    public async Task Changing_the_email_and_resending_the_pin_queue_the_family_for_the_server()
    {
        var id = (await _padron.RegisterFamilyAsync(_admin, Family() with { Titular = new HabitanteForm("José", "López", null, null, "jose@correo.mx") })).Id!.Value;
        var familia = await FamiliaAsync(id);

        Assert.Equal("Escriba el correo de la familia: ahí le llega su PIN para la app.",
            (await _padron.UpdateFamiliaAsync(_admin, id, familia.Name, familia.ViviendaId, familia.HeadId, email: " ")).Error);
        Assert.True((await _padron.UpdateFamiliaAsync(_admin, id, familia.Name, familia.ViviendaId, familia.HeadId, email: "Nuevo@Correo.mx")).Success);
        Assert.Equal("nuevo@correo.mx", (await FamiliaAsync(id)).Email);

        var resend = await _padron.ResendPinAsync(_admin, id);
        Assert.True(resend.Success, resend.Error);
        Assert.Equal("El PIN nuevo se enviará a nuevo@correo.mx.", resend.Notice);
        var payload = JsonDocument.Parse((await OutboxAsync())[^1].PayloadJson).RootElement;
        Assert.True(payload.GetProperty("resend_pin").GetBoolean());
        Assert.Equal("nuevo@correo.mx", payload.GetProperty("email").GetString());

        // Una familia sin correo no puede recibir su PIN.
        await using (var db = _db.CreateDbContext())
        {
            await db.Familias.Where(f => f.Id == id).ExecuteUpdateAsync(u => u.SetProperty(f => f.Email, (string?)null));
        }
        Assert.Equal("La familia no tiene correo. Escríbalo y guarde para enviarle su PIN.", (await _padron.ResendPinAsync(_admin, id)).Error);
    }

    [Fact]
    public async Task Server_tells_the_desktop_when_the_pin_was_sent()
    {
        var id = Guid.NewGuid();
        var payload = JsonDocument.Parse($$"""
            {"id":"{{id}}","vivienda_id":"{{Guid.NewGuid()}}","name":"López","head_id":null,"email":"lopez@correo.mx",
             "pin_sent_at":"2026-11-09T19:00:00+00:00","is_active":true,"updated_at":"2026-11-09T19:00:00+00:00"}
            """).RootElement;

        await using (var db = _db.CreateDbContext())
        {
            await new FamiliasChangeApplier().ApplyAsync(db, new ServerChange(1, "familias", id, "update", payload, DateTimeOffset.UtcNow), default);
            await db.SaveChangesAsync();
        }

        var familia = await FamiliaAsync(id);
        Assert.Equal("lopez@correo.mx", familia.Email);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 19, 0, 0, TimeSpan.Zero), familia.PinSentAt);
    }
}
