using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Users;

/// <summary>Aplica la versión del servidor de cada usuario (el servidor manda).</summary>
public class UsersChangeApplier : IChangeApplier
{
    public string Entity => LocalUser.Entity;

    public async Task ApplyAsync(SinaguaDbContext db, ServerChange change, CancellationToken ct)
    {
        if (change.Payload is not { } payload)
        {
            return;
        }

        var user = await db.Set<LocalUser>().FindAsync([change.EntityId], ct);
        if (user is null)
        {
            user = new LocalUser { Id = change.EntityId };
            db.Add(user);
        }

        user.Name = payload.GetProperty("name").GetString() ?? "";
        user.Email = payload.GetProperty("email").GetString() ?? "";
        user.Role = payload.GetProperty("role").GetString() ?? "";
        user.IsActive = payload.GetProperty("is_active").GetBoolean();
        user.LastLoginAt = payload.TryGetProperty("last_login_at", out var last) && last.ValueKind == JsonValueKind.String
            ? last.GetDateTimeOffset()
            : null;
        user.ServerUpdatedAt = payload.TryGetProperty("updated_at", out var updated) ? updated.GetString() : null;
        user.UpdatedAt = change.ChangedAt;
    }

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct)
        => db.Set<LocalUser>().ExecuteDeleteAsync(ct);
}
