using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

public sealed class AuthServiceTests : IDisposable
{
    private const string Email = "tesorero@sanisidro.mx";
    private const string Password = "clave-correcta";

    private readonly TestDb _db = new();
    private readonly FakeApi _api = new();
    private readonly InMemoryTokenStore _tokens = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-10-01T12:00:00Z"));
    private readonly ConnectivityMonitor _connectivity;
    private readonly SyncService _sync;
    private readonly AuthService _auth;
    private readonly List<SessionEndReason> _ended = [];

    public AuthServiceTests()
    {
        // FakeApi decide si hay sesión según el token que tenga el AuthService.
        _api.HasSession = false;
        var api = new TokenAwareApi(_api, _tokens);
        _connectivity = new ConnectivityMonitor(api);
        _sync = new SyncService(_db, api, []);
        _auth = new AuthService(_db, api, _tokens, _connectivity, _sync, time: _time);
        _auth.SessionEnded += (_, reason) => _ended.Add(reason);
        _api.AddUser(Email, Password);
    }

    public void Dispose()
    {
        _auth.Dispose();
        _db.Dispose();
    }

    private async Task<LocalCredential?> CredentialAsync()
    {
        await using var db = _db.CreateDbContext();
        return await db.Credentials.SingleOrDefaultAsync(c => c.Email == Email);
    }

    /// <summary>Espera a que terminen los manejadores de eventos que corren en segundo plano.</summary>
    private static Task SettleAsync() => Task.Delay(100);

    [Fact]
    public async Task Online_login_gets_token_and_stores_only_a_hash()
    {
        var result = await _auth.LoginAsync("  Tesorero@SanIsidro.mx ", Password);

        Assert.True(result.Success);
        Assert.False(result.Session!.StartedOffline);
        Assert.Equal("administrador", result.Session.Panel);
        Assert.Equal("San Isidro", result.Session.CommunityName);
        Assert.Equal(_api.CurrentToken, _tokens.Token);

        var credential = await CredentialAsync();
        Assert.NotNull(credential);
        Assert.DoesNotContain(Password, credential!.PasswordHash);
        Assert.True(PasswordHasher.Verify(Password, credential.PasswordHash));
    }

    [Fact]
    public async Task Wrong_password_online_is_rejected_and_nothing_is_stored()
    {
        var result = await _auth.LoginAsync(Email, "mala");

        Assert.False(result.Success);
        Assert.Equal("Correo o contraseña incorrectos.", result.Error);
        Assert.Null(await CredentialAsync());
    }

    [Fact]
    public async Task Offline_login_works_after_a_previous_online_login()
    {
        await _auth.LoginAsync(Email, Password);
        await _auth.LogoutAsync();

        _api.Offline = true;
        var result = await _auth.LoginAsync(Email, Password);

        Assert.True(result.Success);
        Assert.True(result.Session!.StartedOffline);
        Assert.Null(_tokens.Token);
    }

    [Fact]
    public async Task Offline_login_is_refused_for_users_never_seen_on_this_device()
    {
        _api.Offline = true;

        var result = await _auth.LoginAsync(Email, Password);

        Assert.False(result.Success);
        Assert.Contains("aún no ha iniciado sesión en este equipo", result.Error);
    }

    [Fact]
    public async Task Offline_lockout_after_5_failures_for_15_minutes()
    {
        await _auth.LoginAsync(Email, Password);
        await _auth.LogoutAsync();
        _api.Offline = true;

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("Correo o contraseña incorrectos.", (await _auth.LoginAsync(Email, "mala")).Error);
        }
        Assert.Contains("15 min", (await _auth.LoginAsync(Email, "mala")).Error);
        Assert.False((await _auth.LoginAsync(Email, Password)).Success);

        _time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        Assert.True((await _auth.LoginAsync(Email, Password)).Success);
    }

    [Fact]
    public async Task Session_closes_after_30_minutes_without_activity()
    {
        await _auth.LoginAsync(Email, Password);
        await _connectivity.CheckNowAsync(); // con internet

        _time.Advance(TimeSpan.FromMinutes(20));
        _auth.TouchActivity();
        _time.Advance(TimeSpan.FromMinutes(20));
        Assert.False(await _auth.CheckIdleAsync());

        _time.Advance(TimeSpan.FromMinutes(11));
        Assert.True(await _auth.CheckIdleAsync());
        Assert.Null(_auth.Current);
        Assert.Equal([SessionEndReason.Idle], _ended);
        Assert.Equal(1, _api.Logouts);
    }

    [Fact]
    public async Task Without_internet_the_session_never_closes_for_inactivity()
    {
        await _auth.LoginAsync(Email, Password);
        _api.Offline = true;
        await _connectivity.CheckNowAsync();

        _time.Advance(TimeSpan.FromHours(5));
        Assert.False(await _auth.CheckIdleAsync());
        Assert.NotNull(_auth.Current);
        Assert.Empty(_ended);

        // Al volver la conexión, los 30 minutos empiezan a contar desde ese momento.
        _api.Offline = false;
        await _connectivity.CheckNowAsync();
        _time.Advance(TimeSpan.FromMinutes(20));
        Assert.False(await _auth.CheckIdleAsync());
        Assert.NotNull(_auth.Current);
    }

    [Fact]
    public async Task Server_errors_do_not_close_the_session()
    {
        await _auth.LoginAsync(Email, Password);
        _tokens.Token = null;
        _api.LoginError = "server_error";
        await _auth.ReauthenticateAsync();
        Assert.NotNull(_auth.Current);
        Assert.Empty(_ended);
    }

    [Fact]
    public async Task Offline_session_gets_a_token_when_the_network_returns()
    {
        await _auth.LoginAsync(Email, Password);
        await _auth.LogoutAsync();
        _api.Offline = true;
        await _connectivity.CheckNowAsync();
        await _auth.LoginAsync(Email, Password);
        Assert.False(_auth.HasServerToken);

        _api.Offline = false;
        await _connectivity.CheckNowAsync();
        await SettleAsync();

        Assert.True(_auth.HasServerToken);
        Assert.NotNull(_auth.Current);
    }

    [Fact]
    public async Task User_deactivated_while_offline_is_logged_out_when_network_returns()
    {
        await _auth.LoginAsync(Email, Password);
        await _auth.LogoutAsync();
        _api.Offline = true;
        await _connectivity.CheckNowAsync();
        await _auth.LoginAsync(Email, Password);

        _api.LoginError = "account_inactive";
        _api.Offline = false;
        await _connectivity.CheckNowAsync();
        await SettleAsync();

        Assert.Null(_auth.Current);
        Assert.Equal([SessionEndReason.Logout, SessionEndReason.Deactivated], _ended);
        Assert.Null(await CredentialAsync());

        // Ya no puede entrar sin red con la credencial borrada.
        _api.Offline = true;
        Assert.False((await _auth.LoginAsync(Email, Password)).Success);
    }

    [Fact]
    public async Task Deactivation_detected_during_sync_ends_session_and_forgets_credential()
    {
        await _auth.LoginAsync(Email, Password);

        _api.SyncError = "account_inactive";
        var report = await _sync.RunOnceAsync();
        await SettleAsync();

        Assert.Equal("account_inactive", report.ErrorCode);
        Assert.Null(_auth.Current);
        Assert.Equal([SessionEndReason.Deactivated], _ended);
        Assert.Null(await CredentialAsync());
    }

    [Fact]
    public async Task Expired_token_during_sync_is_renewed_silently()
    {
        await _auth.LoginAsync(Email, Password);
        var firstToken = _tokens.Token;

        _api.SyncError = "unauthenticated";
        await _sync.RunOnceAsync();
        await SettleAsync();

        Assert.NotNull(_auth.Current);
        Assert.NotNull(_tokens.Token);
        Assert.NotEqual(firstToken, _tokens.Token);
    }

    [Fact]
    public async Task Superadmin_does_not_sync_community_data()
    {
        _api.AddUser("root@x.mx", Password, panel: Panels.SuperAdmin);
        await _auth.LoginAsync("root@x.mx", Password);

        var report = await _sync.RunOnceAsync();

        Assert.Equal(SyncState.Idle, report.State);
        Assert.Empty(_api.Registrations);
        Assert.Contains("superadministrador", report.Message);
    }

    [Fact]
    public async Task Roles_without_desktop_panel_are_refused()
    {
        _api.AddUser("vecino@x.mx", Password, panel: "habitante");

        var result = await _auth.LoginAsync("vecino@x.mx", Password);

        Assert.False(result.Success);
        Assert.Contains("no usa la aplicación de escritorio", result.Error);
        Assert.Null(_tokens.Token);
    }

    [Fact]
    public async Task Account_of_another_community_can_use_this_device_and_old_data_is_erased()
    {
        var oldCommunity = Guid.NewGuid();
        await using (var db = _db.CreateDbContext())
        {
            await db.SetSettingAsync(SettingKeys.CommunityId, oldCommunity.ToString());
            await db.SetSettingAsync(SettingKeys.DeviceId, Guid.NewGuid().ToString());
            await db.SetSettingAsync(SettingKeys.ReceiptPrefix, "E04");
            await db.SetSettingAsync(SettingKeys.ReceiptCounter, "37");
            db.Users.Add(new Sinagua.Core.Users.LocalUser { Name = "Persona de la otra comunidad", Email = "otra@x.mx", Role = "cobrador" });
            db.Credentials.Add(new LocalCredential { UserId = Guid.NewGuid(), Email = "otra@x.mx", Name = "Otra", Panel = "cobrador", PasswordHash = "x", CommunityId = oldCommunity, CommunityName = "La Cañada" });
            await db.SaveChangesAsync();
        }

        var result = await _auth.LoginAsync(Email, Password);

        Assert.True(result.Success, result.Error);
        await using (var check = _db.CreateDbContext())
        {
            Assert.Empty(await check.Users.ToListAsync());
            Assert.Null(await check.Credentials.SingleOrDefaultAsync(c => c.Email == "otra@x.mx"));
            Assert.Null(await check.GetSettingAsync(SettingKeys.ReceiptPrefix));
            Assert.Null(await check.GetSettingAsync(SettingKeys.ReceiptCounter));
            Assert.Null(await check.GetSettingAsync(SettingKeys.CommunityId));
        }
        Assert.NotNull(await CredentialAsync());
    }

    [Fact]
    public async Task Pending_changes_of_another_community_are_never_erased()
    {
        var oldCommunity = Guid.NewGuid();
        await using (var db = _db.CreateDbContext())
        {
            await db.SetSettingAsync(SettingKeys.CommunityId, oldCommunity.ToString());
            db.Credentials.Add(new LocalCredential { UserId = Guid.NewGuid(), Email = "otra@x.mx", Name = "Otra", Panel = "cobrador", PasswordHash = "x", CommunityId = oldCommunity, CommunityName = "La Cañada" });
            db.Record(new Sinagua.Core.Users.LocalUser { Name = "Pendiente", Email = "p@x.mx", Role = "cobrador" }, SyncOp.Create);
            await db.SaveChangesAsync();
        }

        var result = await _auth.LoginAsync(Email, Password);

        Assert.False(result.Success);
        Assert.StartsWith("Este equipo tiene 1 cambio(s) de la comunidad La Cañada que todavía no se envían.", result.Error);
        await using var check = _db.CreateDbContext();
        Assert.Equal(1, await check.Outbox.CountAsync());
        Assert.Null(_tokens.Token);
    }

    [Fact]
    public async Task Login_failure_from_server_for_inactive_account_forgets_local_credential()
    {
        await _auth.LoginAsync(Email, Password);
        await _auth.LogoutAsync();

        _api.LoginError = "account_inactive";
        var result = await _auth.LoginAsync(Email, Password);

        Assert.False(result.Success);
        Assert.Null(await CredentialAsync());
    }

    /// <summary>Hace que FakeApi.HasSession refleje el token guardado, como el cliente real.</summary>
    private sealed class TokenAwareApi(FakeApi inner, ITokenStore tokens) : ISinaguaApi
    {
        public bool HasSession => !string.IsNullOrEmpty(tokens.Token);

        public Task<HealthResponse> HealthAsync(CancellationToken ct = default) => inner.HealthAsync(ct);

        public Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default) => inner.LoginAsync(request, ct);

        public Task LogoutAsync(CancellationToken ct = default) => inner.LogoutAsync(ct);

        public Task<DeviceResponse> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct = default) => inner.RegisterDeviceAsync(request, ct);

        public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default) => inner.PushAsync(request, ct);

        public Task<PullResponse> PullAsync(Guid deviceId, long cursor, int limit, CancellationToken ct = default) => inner.PullAsync(deviceId, cursor, limit, ct);

        public Task<IReadOnlyList<CommunitySummary>> ListCommunitiesAsync(CancellationToken ct = default) => inner.ListCommunitiesAsync(ct);

        public Task<CommunitySummary> CreateCommunityAsync(CreateCommunityRequest request, CancellationToken ct = default) => inner.CreateCommunityAsync(request, ct);

        public Task UploadComprobanteAsync(Guid gastoId, Guid deviceId, string filePath, CancellationToken ct = default) => inner.UploadComprobanteAsync(gastoId, deviceId, filePath, ct);

        public Task<ComprobanteFile> DownloadComprobanteAsync(Guid gastoId, CancellationToken ct = default) => inner.DownloadComprobanteAsync(gastoId, ct);
    }
}
