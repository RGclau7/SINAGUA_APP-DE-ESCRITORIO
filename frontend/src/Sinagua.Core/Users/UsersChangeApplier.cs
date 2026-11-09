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
        user.GivenNames = Text(payload, "given_names") ?? user.Name;
        user.PaternalSurname = Text(payload, "paternal_surname") ?? "";
        user.MaternalSurname = Text(payload, "maternal_surname");
        user.Phone = Text(payload, "phone") ?? "";
        user.Address = Text(payload, "address") ?? "";
        user.Email = payload.GetProperty("email").GetString() ?? "";
        user.Role = payload.GetProperty("role").GetString() ?? "";
        user.IsActive = payload.GetProperty("is_active").GetBoolean();
        user.IsPending = payload.TryGetProperty("status", out var status) && status.ValueKind == System.Text.Json.JsonValueKind.String && status.GetString() == "pending";
        user.LastLoginAt = payload.TryGetProperty("last_login_at", out var last) && last.ValueKind == JsonValueKind.String
            ? last.GetDateTimeOffset()
            : null;
        user.ServerUpdatedAt = payload.TryGetProperty("updated_at", out var updated) ? updated.GetString() : null;
        user.UpdatedAt = change.ChangedAt;
    }

    private static string? Text(JsonElement payload, string property)
        => payload.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public Task ClearAsync(SinaguaDbContext db, CancellationToken ct)
        => db.Set<LocalUser>().ExecuteDeleteAsync(ct);
}
