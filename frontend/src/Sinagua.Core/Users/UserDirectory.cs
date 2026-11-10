using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;

namespace Sinagua.Core.Users;

public enum UserSyncState
{
    Synced,
    Pending,
    Rejected,
}

public record UserRow(LocalUser User, UserSyncState State, string? Message);

public record UserPage(IReadOnlyList<UserRow> Rows, int Page, int TotalPages, int Total);

public record UserResult(bool Success, string? Error = null, LocalUser? User = null)
{
    public static UserResult Fail(string error) => new(false, error);
}

/// <summary>
/// Gestión de usuarios en el escritorio (CDU25 a CDU28), sin esperar a la red: valida,
/// guarda en SQLite y encola la mutación. El servidor vuelve a validar al sincronizar.
/// </summary>
public class UserDirectory(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    public const int PageSize = 20;
    public const int MinPasswordLength = 10;

    /// <summary>Costo bcrypt; el servidor acepta de 10 a 14 y re-hashea al primer login si difiere.</summary>
    public const int BcryptCost = 12;

    public static readonly IReadOnlyList<string> AssignableRoles = [Panels.Admin, Panels.Cobrador, "habitante"];

    public async Task<UserPage> ListAsync(UserSession session, string? search = null, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Se filtra en memoria para no depender de mayúsculas ni acentos (SQLite no los ignora).
        var found = (await db.Set<LocalUser>().AsNoTracking().ToListAsync(ct))
            .Where(u => Padron.PadronDirectory.SearchMatches(search, $"{u.Name} {u.Email}"))
            .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var total = found.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);

        var users = found.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var ids = users.Select(u => u.Id).ToList();
        var latest = (await db.Outbox
                .Where(o => o.Entity == LocalUser.Entity && ids.Contains(o.EntityId))
                .ToListAsync(ct))
            .GroupBy(o => o.EntityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Sequence).First());

        var rows = users.Select(u =>
        {
            if (!latest.TryGetValue(u.Id, out var m))
            {
                return new UserRow(u, UserSyncState.Synced, null);
            }

            return m.Status switch
            {
                OutboxStatus.Pending => new UserRow(u, UserSyncState.Pending, "Guardado en este equipo; se enviará cuando haya internet."),
                OutboxStatus.Rejected => new UserRow(u, UserSyncState.Rejected, m.RejectionMessage),
                _ => new UserRow(u, UserSyncState.Synced, m.ServerNotices),
            };
        }).ToList();

        return new UserPage(rows, page, totalPages, total);
    }

    /// <summary>
    /// CDU25: alta con rol inicial. Sin contraseña (lo normal), la cuenta queda "por activar":
    /// el servidor le manda un PIN a su correo y la persona pone su contraseña y su foto.
    /// </summary>
    public async Task<UserResult> CreateAsync(UserSession session, PersonForm person, string email, string role, string? password = null, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        email = NormalizeEmail(email);
        person = Registration.Normalize(person);

        var error = Registration.Validate(person) ?? ValidateFields(email, role) ?? ValidatePassword(password, required: false);
        if (error is not null)
        {
            return UserResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Set<LocalUser>().AnyAsync(u => u.Email == email, ct))
        {
            return UserResult.Fail("Ese correo ya está registrado.");
        }

        var conClave = !string.IsNullOrEmpty(password);
        var user = new LocalUser
        {
            Email = email,
            Role = role,
            IsActive = true,
            IsPending = !conClave,
            PasswordHash = conClave ? HashPassword(password!) : null,
        };
        Apply(user, person);
        db.Record(user, SyncOp.Create);
        await db.SaveChangesAsync(ct);

        return new UserResult(true, User: user);
    }

    /// <summary>CDU26: edita datos, rol y, si se indica, la contraseña.</summary>
    public async Task<UserResult> UpdateAsync(UserSession session, Guid id, PersonForm person, string email, string role, string? newPassword, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        email = NormalizeEmail(email);
        person = Registration.Normalize(person);

        var error = Registration.Validate(person) ?? ValidateFields(email, role) ?? ValidatePassword(newPassword, required: false);
        if (error is not null)
        {
            return UserResult.Fail(error);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Set<LocalUser>().FindAsync([id], ct);
        if (user is null)
        {
            return UserResult.Fail("Usuario no encontrado.");
        }
        if (await db.Set<LocalUser>().AnyAsync(u => u.Email == email && u.Id != id, ct))
        {
            return UserResult.Fail("Ese correo ya está registrado.");
        }
        if (role != user.Role)
        {
            if (id == session.UserId)
            {
                return UserResult.Fail("No puede cambiar su propio rol.");
            }
            if (user.Role == Panels.Admin && user.IsActive && !await HasOtherActiveAdminAsync(db, id, ct))
            {
                return UserResult.Fail("La comunidad debe conservar al menos un administrador activo.");
            }
        }

        Apply(user, person);
        user.Email = email;
        user.Role = role;
        user.PasswordHash = string.IsNullOrEmpty(newPassword) ? null : HashPassword(newPassword);
        db.Record(user, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new UserResult(true, User: user);
    }

    /// <summary>CDU27 y CDU28.</summary>
    public async Task<UserResult> SetActiveAsync(UserSession session, Guid id, bool active, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Set<LocalUser>().FindAsync([id], ct);
        if (user is null)
        {
            return UserResult.Fail("Usuario no encontrado.");
        }
        if (user.IsActive == active)
        {
            return UserResult.Fail(active ? "El usuario ya está activo." : "El usuario ya está desactivado.");
        }
        if (!active && id == session.UserId)
        {
            return UserResult.Fail("No puede desactivar su propia cuenta.");
        }
        if (!active && user.Role == Panels.Admin && !await HasOtherActiveAdminAsync(db, id, ct))
        {
            return UserResult.Fail("La comunidad debe conservar al menos un administrador activo.");
        }

        user.IsActive = active;
        user.PasswordHash = null;
        db.Record(user, SyncOp.Update);
        await db.SaveChangesAsync(ct);

        return new UserResult(true, User: user);
    }

    /// <summary>
    /// Quita del equipo un alta que el servidor rechazó (nunca existió en el servidor).
    /// </summary>
    public async Task<UserResult> DiscardRejectedAsync(UserSession session, Guid id, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var messages = await db.Outbox.Where(o => o.Entity == LocalUser.Entity && o.EntityId == id).ToListAsync(ct);
        if (messages.Count == 0 || messages.Any(m => m.Status != OutboxStatus.Rejected) || messages.All(m => m.Op != SyncOp.Create))
        {
            return UserResult.Fail("Solo se puede descartar un alta que el servidor no aceptó.");
        }

        await db.Set<LocalUser>().Where(u => u.Id == id).ExecuteDeleteAsync(ct);
        return new UserResult(true);
    }

    public static string HashPassword(string password)
        => BCrypt.Net.BCrypt.HashPassword(password, BCrypt.Net.BCrypt.GenerateSalt(BcryptCost, 'y'));

    private static async Task<bool> HasOtherActiveAdminAsync(SinaguaDbContext db, Guid exceptId, CancellationToken ct)
        => await db.Set<LocalUser>().AnyAsync(u => u.Id != exceptId && u.Role == Panels.Admin && u.IsActive, ct);

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    private static void Apply(LocalUser user, PersonForm person)
    {
        user.GivenNames = person.GivenNames;
        user.PaternalSurname = person.PaternalSurname;
        user.MaternalSurname = person.MaternalSurname;
        user.Phone = person.Phone;
        user.Address = person.Address;
        user.Name = person.FullName;
    }

    private static string? ValidateFields(string email, string role)
    {
        if (!Registration.IsEmail(email))
        {
            return "El correo no es válido.";
        }
        if (!AssignableRoles.Contains(role))
        {
            return "Rol no válido.";
        }

        return null;
    }

    private static string? ValidatePassword(string? password, bool required)
    {
        if (string.IsNullOrEmpty(password))
        {
            return required ? $"La contraseña es obligatoria (mínimo {MinPasswordLength} caracteres)." : null;
        }

        return password.Length < MinPasswordLength ? $"La contraseña debe tener al menos {MinPasswordLength} caracteres." : null;
    }

    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador gestiona usuarios.");
        }
    }
}
