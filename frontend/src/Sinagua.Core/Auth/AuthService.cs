using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sinagua.Core.Api;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Auth;

public class AuthOptions
{
    public int MaxAttempts { get; init; } = 5;

    public TimeSpan Lockout { get; init; } = TimeSpan.FromMinutes(15);

    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>
/// Sesión de la app de escritorio.
/// - Con red: valida en la API, guarda el token y actualiza la credencial local (hash).
/// - Sin red: solo entra quien ya inició sesión antes en este equipo, verificando el hash local.
/// - La contraseña se conserva solo en memoria durante la sesión para renovar el token cuando
///   vuelve la red o expira; nunca se escribe en disco.
/// - Si la API dice que el usuario fue desactivado, se cierra la sesión y se borra su credencial.
/// </summary>
public sealed class AuthService : IDisposable
{
    private readonly IDbContextFactory<SinaguaDbContext> _dbFactory;
    private readonly ISinaguaApi _api;
    private readonly ITokenStore _tokens;
    private readonly ConnectivityMonitor _connectivity;
    private readonly SyncService _sync;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _password;
    private DateTimeOffset _lastActivity;

    public AuthService(
        IDbContextFactory<SinaguaDbContext> dbFactory,
        ISinaguaApi api,
        ITokenStore tokens,
        ConnectivityMonitor connectivity,
        SyncService sync,
        AuthOptions? options = null,
        TimeProvider? time = null,
        ILogger<AuthService>? logger = null)
    {
        _dbFactory = dbFactory;
        _api = api;
        _tokens = tokens;
        _connectivity = connectivity;
        _sync = sync;
        Options = options ?? new AuthOptions();
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AuthService>.Instance;

        _connectivity.StatusChanged += OnConnectivityChanged;
        _sync.Completed += OnSyncCompleted;
        _sync.IsAllowed = () => Current?.Panel != Panels.SuperAdmin;
    }

    public AuthOptions Options { get; }

    public UserSession? Current { get; private set; }

    public bool HasServerToken => !string.IsNullOrEmpty(_tokens.Token);

    public event EventHandler<SessionEndReason>? SessionEnded;

    public async Task<LoginResult> LoginAsync(string email, string password, CancellationToken ct = default)
        => await LoginAsync(email, password, null, ct);

    /// <summary>
    /// Con <paramref name="twoFactorCode"/>: el código de 6 números que llegó al correo (solo la
    /// primera vez que un administrador entra en este equipo; después el equipo queda de confianza
    /// y la entrada sin internet funciona con la credencial guardada).
    /// </summary>
    public async Task<LoginResult> LoginAsync(string email, string password, string? twoFactorCode, CancellationToken ct = default)
    {
        email = email.Trim().ToLowerInvariant();
        if (email.Length == 0 || password.Length == 0)
        {
            return LoginResult.Fail("Escriba su correo y contraseña.");
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_connectivity.IsOnline || await _connectivity.CheckNowAsync(ct))
            {
                try
                {
                    var code = string.IsNullOrWhiteSpace(twoFactorCode) ? null : twoFactorCode.Trim();
                    var response = await _api.LoginAsync(new LoginRequest(email, password, await DeviceIdAsync(ct), code), ct);
                    return await CompleteOnlineLoginAsync(response, password, ct);
                }
                catch (ApiException ex) when (ex.Code == "two_factor_required")
                {
                    return LoginResult.Code(ex.Message);
                }
                catch (ApiException ex)
                {
                    if (ex.Code is "account_inactive" or "community_inactive")
                    {
                        await ForgetCredentialAsync(email, ct);
                    }

                    return LoginResult.Fail(ex.Message);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    _logger.LogInformation(ex, "Sin conexión al iniciar sesión; se intenta con la credencial local");
                }
            }

            return await LoginOfflineAsync(email, password, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Primer acceso de una cuenta dada de alta por correo: PIN, contraseña nueva y foto. Necesita
    /// internet. Devuelve null si salió bien, o el mensaje a mostrar.
    /// </summary>
    public async Task<string?> ActivateAccountAsync(ActivateAccountRequest request, CancellationToken ct = default)
    {
        try
        {
            await _api.ActivateAccountAsync(request with { Email = request.Email.Trim().ToLowerInvariant(), Pin = request.Pin.Trim(), DeviceId = await DeviceIdAsync(ct) }, ct);
            return null;
        }
        catch (ApiException ex)
        {
            return ex.Describe();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Sin conexión: para activar la cuenta se necesita internet.";
        }
    }

    public async Task LogoutAsync(SessionEndReason reason = SessionEndReason.Logout)
    {
        if (Current is null)
        {
            return;
        }

        if (HasServerToken && reason != SessionEndReason.Deactivated)
        {
            try
            {
                await _api.LogoutAsync();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
            {
                // El token expira solo; no se bloquea la salida por falta de red.
            }
        }

        End(reason);
    }

    /// <summary>Lo llama la interfaz con cada tecla o movimiento del ratón.</summary>
    public void TouchActivity() => _lastActivity = _time.GetUtcNow();

    /// <summary>
    /// Cierra la sesión si lleva más del tiempo de inactividad sin uso. Devuelve true si la cerró.
    /// Sin internet nunca se cierra: en campo no habría forma segura de volver a validar la cuenta
    /// y se cortaría el trabajo; el tiempo vuelve a contar desde que regresa la conexión.
    /// </summary>
    public async Task<bool> CheckIdleAsync()
    {
        if (Current is null)
        {
            return false;
        }

        if (!_connectivity.IsOnline)
        {
            _lastActivity = _time.GetUtcNow();
            return false;
        }

        if (_time.GetUtcNow() - _lastActivity < Options.IdleTimeout)
        {
            return false;
        }

        await LogoutAsync(SessionEndReason.Idle);
        return true;
    }

    /// <summary>
    /// Obtiene un token nuevo con la contraseña en memoria: al volver la red tras una sesión sin
    /// conexión, o cuando el token expiró.
    /// </summary>
    public async Task ReauthenticateAsync(CancellationToken ct = default)
    {
        var session = Current;
        var password = _password;
        if (session is null || password is null)
        {
            return;
        }

        await _gate.WaitAsync(ct);
        try
        {
            var response = await _api.LoginAsync(new LoginRequest(session.Email, password, await DeviceIdAsync(ct)), ct);
            if (response.User.Id != session.UserId)
            {
                End(SessionEndReason.Expired);
                return;
            }

            _tokens.Token = response.Token;
            await SaveCredentialAsync(response.User, password, ct);
        }
        catch (ApiException ex)
        {
            await HandleServerRejectionAsync(ex.Code, session);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Sigue sin red; se reintentará al reconectar.
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<LoginResult> CompleteOnlineLoginAsync(LoginResponse response, string password, CancellationToken ct)
    {
        var user = response.User;
        _tokens.Token = response.Token;

        if (user.Panel is null || !Panels.Desktop.Contains(user.Panel))
        {
            await LogoutServerQuietlyAsync();
            return LoginResult.Fail("Su rol no usa la aplicación de escritorio.");
        }

        await using (var db = await _dbFactory.CreateDbContextAsync(ct))
        {
            // Cualquier cuenta entra en cualquier equipo. Si el equipo tenía datos de otra
            // comunidad, se borran (para no mezclarlas) y el equipo se registra de nuevo, salvo que
            // queden cambios sin enviar: esos no se pierden.
            var deviceCommunity = await db.GetSettingAsync(SettingKeys.CommunityId, ct);
            if (deviceCommunity is not null && user.Community is not null && user.Community.Id.ToString() != deviceCommunity)
            {
                var pending = await LocalData.PendingAsync(db, ct);
                if (pending > 0)
                {
                    await LogoutServerQuietlyAsync();
                    var previous = (await db.Credentials.AsNoTracking().ToListAsync(ct))
                        .FirstOrDefault(c => c.CommunityId?.ToString() == deviceCommunity)?.CommunityName;
                    return LoginResult.Fail(
                        $"Este equipo tiene {pending} cambio(s) de la comunidad {previous ?? "anterior"} que todavía no se envían. "
                        + "Entre con una cuenta de esa comunidad, con internet, para enviarlos; después podrá usar este equipo con otra comunidad.");
                }

                await LocalData.ResetAsync(db, ct);
                _logger.LogInformation("El equipo pasó a otra comunidad; se borraron los datos locales de la anterior");
            }
        }

        await SaveCredentialAsync(user, password, ct);

        return Start(new UserSession(user.Id, user.Name, user.Email, user.Panel, user.Roles,
            user.Community?.Id, user.Community?.Name, StartedOffline: false) { PendingLegal = user.LegalPendiente ?? [] }, password);
    }

    private async Task<LoginResult> LoginOfflineAsync(string email, string password, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var credential = await db.Credentials.SingleOrDefaultAsync(c => c.Email == email, ct);
        if (credential is null)
        {
            return LoginResult.Fail("Sin conexión. Este usuario aún no ha iniciado sesión en este equipo; conéctese a internet para la primera vez.");
        }

        var now = _time.GetUtcNow();
        if (credential.LockedUntil > now)
        {
            return LoginResult.Fail(LockedMessage(credential.LockedUntil.Value - now));
        }

        if (!PasswordHasher.Verify(password, credential.PasswordHash))
        {
            credential.FailedAttempts = credential.LockedUntil is null ? credential.FailedAttempts + 1 : 1;
            credential.LockedUntil = credential.FailedAttempts >= Options.MaxAttempts ? now + Options.Lockout : null;
            await db.SaveChangesAsync(ct);

            return LoginResult.Fail(credential.LockedUntil is null ? "Correo o contraseña incorrectos." : LockedMessage(Options.Lockout));
        }

        // Los datos del equipo son de una sola comunidad (defensa; al cambiar de comunidad se borran las credenciales).
        var deviceCommunity = await db.GetSettingAsync(SettingKeys.CommunityId, ct);
        if (deviceCommunity is not null && credential.CommunityId is { } own && own.ToString() != deviceCommunity)
        {
            return LoginResult.Fail("Sin conexión. Este equipo tiene datos de otra comunidad; conéctese a internet para entrar con esta cuenta.");
        }

        credential.FailedAttempts = 0;
        credential.LockedUntil = null;
        await db.SaveChangesAsync(ct);

        _tokens.Token = null;
        var roles = credential.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries);
        return Start(new UserSession(credential.UserId, credential.Name, credential.Email, credential.Panel, roles,
            credential.CommunityId, credential.CommunityName, StartedOffline: true), password);
    }

    /// <summary>Tras aceptar el aviso de privacidad, la sesión ya no tiene pendientes.</summary>
    public void MarkLegalAccepted()
    {
        if (Current is not null)
        {
            Current = Current with { PendingLegal = [] };
        }
    }

    private LoginResult Start(UserSession session, string password)
    {
        _password = password;
        Current = session;
        TouchActivity();
        return new LoginResult(true, session);
    }

    private void End(SessionEndReason reason)
    {
        _tokens.Token = null;
        _password = null;
        if (Current is null)
        {
            return;
        }

        Current = null;
        SessionEnded?.Invoke(this, reason);
    }

    private async Task SaveCredentialAsync(UserInfo user, string password, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        // Si el correo cambió de dueño en el servidor, se descarta la credencial vieja.
        var stale = await db.Credentials.Where(c => c.Email == user.Email && c.UserId != user.Id).ToListAsync(ct);
        db.Credentials.RemoveRange(stale);

        var credential = await db.Credentials.FindAsync([user.Id], ct);
        if (credential is null)
        {
            credential = new LocalCredential { UserId = user.Id, Email = user.Email, Name = user.Name, Panel = user.Panel ?? "", PasswordHash = "" };
            db.Credentials.Add(credential);
        }

        credential.Email = user.Email;
        credential.Name = user.Name;
        credential.Panel = user.Panel ?? "";
        credential.Roles = string.Join(',', user.Roles);
        credential.CommunityId = user.Community?.Id;
        credential.CommunityName = user.Community?.Name;
        credential.PasswordHash = PasswordHasher.Hash(password);
        credential.FailedAttempts = 0;
        credential.LockedUntil = null;
        credential.LastOnlineLoginAt = _time.GetUtcNow();

        await db.SaveChangesAsync(ct);
    }

    private async Task ForgetCredentialAsync(string email, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        await db.Credentials.Where(c => c.Email == email).ExecuteDeleteAsync(ct);
    }

    private async Task HandleServerRejectionAsync(string code, UserSession session)
    {
        switch (code)
        {
            case "account_inactive":
                await ForgetCredentialAsync(session.Email);
                End(SessionEndReason.Deactivated);
                break;
            case "community_inactive":
                // Sin la credencial local tampoco entra sin internet mientras siga desactivada.
                await ForgetCredentialAsync(session.Email);
                End(SessionEndReason.CommunityInactive);
                break;
            case "device_other_community":
                End(SessionEndReason.OtherCommunity);
                break;
            case "legal_pendiente":
                // Mientras está en la pantalla del aviso, el servidor aún no lo tiene: no se corta.
                if (session.PendingLegal.Count == 0)
                {
                    End(SessionEndReason.LegalPending);
                }

                break;
            case "invalid_credentials":
                // La contraseña cambió en el servidor: el hash local ya no sirve.
                await ForgetCredentialAsync(session.Email);
                End(SessionEndReason.Expired);
                break;
            default:
                // Errores del servidor, límites de intentos, servidor despertando…: no se cierra
                // la sesión; se sigue trabajando sin conexión y se reintenta después.
                _logger.LogWarning("El servidor rechazó la sesión con {Code}; se sigue sin conexión.", code);
                break;
        }
    }

    private async Task LogoutServerQuietlyAsync()
    {
        try
        {
            await _api.LogoutAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
        }

        _tokens.Token = null;
    }

    private async Task<Guid> DeviceIdAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var stored = await db.GetSettingAsync(SettingKeys.DeviceId, ct);
        if (stored is not null)
        {
            return Guid.Parse(stored);
        }

        var id = Guid.NewGuid();
        await db.SetSettingAsync(SettingKeys.DeviceId, id.ToString(), ct);
        await db.SaveChangesAsync(ct);
        return id;
    }

    private void OnConnectivityChanged(object? sender, bool online)
    {
        if (online && Current is not null && !HasServerToken)
        {
            _ = ReauthenticateAsync();
        }
    }

    private void OnSyncCompleted(object? sender, SyncReport report)
    {
        var session = Current;
        if (session is null || report.State != SyncState.Error || report.ErrorCode is null)
        {
            return;
        }

        if (report.ErrorCode == "unauthenticated")
        {
            // Token expirado (p. ej. tras horas sin red): se renueva con la contraseña en memoria.
            _tokens.Token = null;
            _ = ReauthenticateAsync();
            return;
        }

        if (report.ErrorCode is "account_inactive" or "community_inactive" or "device_other_community" or "legal_pendiente")
        {
            _ = HandleServerRejectionAsync(report.ErrorCode, session);
        }
    }

    private static string LockedMessage(TimeSpan remaining)
        => $"Demasiados intentos fallidos. Intente de nuevo en {Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} min.";

    public void Dispose()
    {
        _connectivity.StatusChanged -= OnConnectivityChanged;
        _sync.Completed -= OnSyncCompleted;
        _gate.Dispose();
    }
}
