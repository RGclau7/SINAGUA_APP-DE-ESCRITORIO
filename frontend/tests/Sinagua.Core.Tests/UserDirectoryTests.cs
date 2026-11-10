using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Tests;

public sealed class UserDirectoryTests : IDisposable
{
    private const string Password = "clave-segura-123";

    private readonly TestDb _db = new();
    private readonly UserDirectory _directory;
    private readonly UserSession _admin = new(Guid.NewGuid(), "Admin", "admin@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    private static PersonForm Person(string given = "Ana", string paternal = "López", string? maternal = null, string phone = "4151234567", string address = "Calle del Pozo 1, San Isidro")
        => new(given, paternal, maternal, phone, address);

    public UserDirectoryTests()
    {
        _directory = new UserDirectory(_db);
    }

    public void Dispose() => _db.Dispose();

    private async Task<LocalUser> SeedServerUserAsync(string name, string email, string role, bool active = true, Guid? id = null)
    {
        await using var db = _db.CreateDbContext();
        var user = new LocalUser { Id = id ?? Guid.NewGuid(), Name = name, Email = email, Role = role, IsActive = active, ServerUpdatedAt = "2026-10-01T12:00:00+00:00" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<OutboxMessage> LastMutationAsync()
    {
        await using var db = _db.CreateDbContext();
        return await db.Outbox.OrderByDescending(o => o.Sequence).FirstAsync();
    }

    [Fact]
    public async Task Create_works_offline_and_queues_bcrypt_hash_never_the_password()
    {
        var result = await _directory.CreateAsync(_admin, Person(" Lupita ", "Hernández ", " Gómez", "+52 (415) 555-0101"), "Lupita@SanIsidro.mx", Panels.Cobrador, Password);

        Assert.True(result.Success, result.Error);
        var message = await LastMutationAsync();
        Assert.Equal("usuarios", message.Entity);
        Assert.Equal(SyncOp.Create, message.Op);
        Assert.DoesNotContain(Password, message.PayloadJson);

        var payload = JsonDocument.Parse(message.PayloadJson).RootElement;
        Assert.Equal("lupita@sanisidro.mx", payload.GetProperty("email").GetString());
        Assert.Equal("Lupita Hernández Gómez", payload.GetProperty("name").GetString());
        Assert.Equal("Lupita", payload.GetProperty("given_names").GetString());
        Assert.Equal("Hernández", payload.GetProperty("paternal_surname").GetString());
        Assert.Equal("Gómez", payload.GetProperty("maternal_surname").GetString());
        Assert.Equal("4155550101", payload.GetProperty("phone").GetString());
        Assert.Equal("Calle del Pozo 1, San Isidro", payload.GetProperty("address").GetString());
        var hash = payload.GetProperty("password_hash").GetString()!;
        Assert.StartsWith("$2y$12$", hash);
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, hash));
        Assert.False(payload.TryGetProperty("sync_entity_name", out _));
    }

    [Theory]
    [InlineData("", "López", "4151234567", "Calle 1, pueblo", "a@x.mx", "cobrador", Password, "El nombre es obligatorio.")]
    [InlineData("Ana", "", "4151234567", "Calle 1, pueblo", "a@x.mx", "cobrador", Password, "El apellido paterno es obligatorio.")]
    [InlineData("Ana", "López", "", "Calle 1, pueblo", "a@x.mx", "cobrador", Password, "El teléfono es obligatorio.")]
    [InlineData("Ana", "López", "41512", "Calle 1, pueblo", "a@x.mx", "cobrador", Password, "El teléfono debe tener 10 dígitos.")]
    [InlineData("Ana", "López", "4151234567", "", "a@x.mx", "cobrador", Password, "La dirección es obligatoria.")]
    [InlineData("Ana", "López", "4151234567", "Calle 1, pueblo", "no-es-correo", "cobrador", Password, "El correo no es válido.")]
    [InlineData("Ana", "López", "4151234567", "Calle 1, pueblo", "a@x.mx", "superadministrador", Password, "Rol no válido.")]
    [InlineData("Ana", "López", "4151234567", "Calle 1, pueblo", "a@x.mx", "cobrador", "corta", "La contraseña debe tener al menos 10 caracteres.")]
    public async Task Create_validates_locally(string given, string paternal, string phone, string address, string email, string role, string password, string error)
    {
        var result = await _directory.CreateAsync(_admin, Person(given, paternal, null, phone, address), email, role, password);

        Assert.False(result.Success);
        Assert.Equal(error, result.Error);
    }

    [Fact]
    public async Task Create_without_password_leaves_the_account_to_be_activated_by_email()
    {
        var result = await _directory.CreateAsync(_admin, Person("Rosa"), "rosa@x.mx", Panels.Cobrador);

        Assert.True(result.Success);
        Assert.True(result.User!.IsPending);
        var payload = JsonDocument.Parse((await LastMutationAsync()).PayloadJson).RootElement;
        Assert.False(payload.TryGetProperty("password_hash", out _));
    }

    [Fact]
    public async Task Duplicate_email_is_rejected_locally()
    {
        await SeedServerUserAsync("Ana", "ana@x.mx", Panels.Cobrador);

        Assert.Equal("Ese correo ya está registrado.", (await _directory.CreateAsync(_admin, Person("Otra"), "ANA@x.mx", Panels.Cobrador, Password)).Error);
    }

    [Fact]
    public async Task Only_admins_manage_users()
    {
        var cobrador = _admin with { Panel = Panels.Cobrador };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.ListAsync(cobrador));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.CreateAsync(cobrador, Person("A"), "a@x.mx", Panels.Cobrador, Password));
    }

    [Fact]
    public async Task Update_sends_server_version_as_base_and_optional_new_password()
    {
        var user = await SeedServerUserAsync("Ana", "ana@x.mx", Panels.Cobrador);

        var result = await _directory.UpdateAsync(_admin, user.Id, Person("Ana María"), "ana@x.mx", Panels.Cobrador, null);

        Assert.True(result.Success);
        var payload = JsonDocument.Parse((await LastMutationAsync()).PayloadJson).RootElement;
        Assert.Equal("Ana María López", payload.GetProperty("name").GetString());
        Assert.Equal("2026-10-01T12:00:00+00:00", payload.GetProperty("base_updated_at").GetString());
        Assert.False(payload.TryGetProperty("password_hash", out _));
    }

    [Fact]
    public async Task Admin_cannot_change_own_role_or_deactivate_self()
    {
        await SeedServerUserAsync("Yo", "admin@x.mx", Panels.Admin, id: _admin.UserId);
        await SeedServerUserAsync("Otro admin", "otro@x.mx", Panels.Admin);

        Assert.Equal("No puede cambiar su propio rol.", (await _directory.UpdateAsync(_admin, _admin.UserId, Person("Yo"), "admin@x.mx", Panels.Cobrador, null)).Error);
        Assert.Equal("No puede desactivar su propia cuenta.", (await _directory.SetActiveAsync(_admin, _admin.UserId, false)).Error);
    }

    [Fact]
    public async Task Last_active_admin_is_protected()
    {
        var onlyAdmin = await SeedServerUserAsync("Único", "unico@x.mx", Panels.Admin);
        await SeedServerUserAsync("Inactivo", "inactivo@x.mx", Panels.Admin, active: false);

        Assert.Contains("al menos un administrador activo", (await _directory.SetActiveAsync(_admin, onlyAdmin.Id, false)).Error);
        Assert.Contains("al menos un administrador activo", (await _directory.UpdateAsync(_admin, onlyAdmin.Id, Person("Único"), "unico@x.mx", Panels.Cobrador, null)).Error);
    }

    [Fact]
    public async Task Activate_and_deactivate_report_current_state()
    {
        var user = await SeedServerUserAsync("Ana", "ana@x.mx", Panels.Cobrador);

        Assert.Equal("El usuario ya está activo.", (await _directory.SetActiveAsync(_admin, user.Id, true)).Error);
        Assert.True((await _directory.SetActiveAsync(_admin, user.Id, false)).Success);
        Assert.False(JsonDocument.Parse((await LastMutationAsync()).PayloadJson).RootElement.GetProperty("is_active").GetBoolean());
        Assert.Equal("El usuario ya está desactivado.", (await _directory.SetActiveAsync(_admin, user.Id, false)).Error);
    }

    [Fact]
    public async Task List_is_paged_searchable_and_shows_sync_state()
    {
        for (var i = 0; i < 22; i++)
        {
            await SeedServerUserAsync($"Usuario {i:D2}", $"u{i}@x.mx", Panels.Cobrador);
        }
        await _directory.CreateAsync(_admin, Person("Xóchitl"), "xochitl@x.mx", Panels.Cobrador, Password);

        var first = await _directory.ListAsync(_admin);
        Assert.Equal(20, first.Rows.Count);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(23, first.Total);

        var found = Assert.Single((await _directory.ListAsync(_admin, "xóch")).Rows);
        Assert.Equal(UserSyncState.Pending, found.State);
    }

    [Fact]
    public async Task Rejected_create_shows_reason_and_can_be_discarded()
    {
        var created = (await _directory.CreateAsync(_admin, Person("Repetida"), "rep@x.mx", Panels.Cobrador, Password)).User!;
        await using (var db = _db.CreateDbContext())
        {
            var message = await db.Outbox.SingleAsync();
            message.Status = OutboxStatus.Rejected;
            message.RejectionMessage = "Ese correo ya está registrado.";
            await db.SaveChangesAsync();
        }

        var row = Assert.Single((await _directory.ListAsync(_admin)).Rows);
        Assert.Equal(UserSyncState.Rejected, row.State);
        Assert.Equal("Ese correo ya está registrado.", row.Message);

        Assert.True((await _directory.DiscardRejectedAsync(_admin, created.Id)).Success);
        Assert.Empty((await _directory.ListAsync(_admin)).Rows);
    }

    [Fact]
    public async Task Server_version_overwrites_local_copy()
    {
        var api = new FakeApi();
        var id = Guid.NewGuid();
        api.ServerChanges.Add(new ServerChange(1, "usuarios", id, "create", JsonDocument.Parse("""
            {"id":"x","name":"Felipe","email":"felipe@x.mx","role":"administrador","is_active":true,"last_login_at":null,"updated_at":"2026-10-01T13:00:00+00:00"}
            """).RootElement, DateTimeOffset.UtcNow));
        var sync = new SyncService(_db, api, [new UsersChangeApplier()]);

        await sync.RunOnceAsync();

        await using var db = _db.CreateDbContext();
        var user = await db.Users.SingleAsync();
        Assert.Equal(id, user.Id);
        Assert.Equal("Felipe", user.Name);
        Assert.Equal("2026-10-01T13:00:00+00:00", user.ServerUpdatedAt);
    }

    [Fact]
    public async Task When_a_user_without_permission_logs_in_the_local_user_list_is_cleared()
    {
        var api = new FakeApi();
        api.ServerChanges.Add(new ServerChange(1, "usuarios", Guid.NewGuid(), "create", JsonDocument.Parse("""
            {"name":"Felipe","email":"felipe@x.mx","role":"administrador","is_active":true,"updated_at":"2026-10-01T13:00:00+00:00"}
            """).RootElement, DateTimeOffset.UtcNow));
        var sync = new SyncService(_db, api, [new UsersChangeApplier()]);
        await sync.RunOnceAsync();

        // Ahora entra un cobrador en el mismo equipo.
        api.Scope = "hidden:usuarios";
        api.HiddenEntities.Add("usuarios");
        await sync.RunOnceAsync();

        await using (var db = _db.CreateDbContext())
        {
            Assert.Empty(await db.Users.ToListAsync());
        }

        // Y luego otra vez el administrador: descarga todo desde el inicio.
        api.Scope = "all";
        api.HiddenEntities.Clear();
        await sync.RunOnceAsync();

        await using var again = _db.CreateDbContext();
        Assert.Single(await again.Users.ToListAsync());
    }

    [Fact]
    public async Task Server_notices_are_kept_for_the_user_row()
    {
        var user = await SeedServerUserAsync("Cobrador", "c@x.mx", Panels.Cobrador);
        await _directory.SetActiveAsync(_admin, user.Id, false);
        var api = new FakeApi
        {
            Decide = m => new PushResult(m.MutationId, "accepted", null, null,
                [new SyncNotice("reassign_viviendas", "El cobrador tiene 2 vivienda(s) asignada(s); deben reasignarse a otro cobrador.")]),
        };

        await new SyncService(_db, api, [new UsersChangeApplier()]).RunOnceAsync();

        var row = Assert.Single((await _directory.ListAsync(_admin)).Rows);
        Assert.Equal(UserSyncState.Synced, row.State);
        Assert.Contains("deben reasignarse", row.Message);
    }

    [Theory]
    [InlineData("gonzalez")]
    [InlineData("GONZALEZ")]
    [InlineData("González")]
    public async Task User_search_finds_gonzalez_without_accents_or_capitals(string search)
    {
        Assert.True((await _directory.CreateAsync(_admin, Person("Laura", "González"), "laura@x.mx", "cobrador", Password)).Success);
        Assert.True((await _directory.CreateAsync(_admin, Person("Pedro", "Ruiz"), "pedro@x.mx", "cobrador", Password)).Success);
        Assert.Single((await _directory.ListAsync(_admin, search)).Rows);
    }
}
