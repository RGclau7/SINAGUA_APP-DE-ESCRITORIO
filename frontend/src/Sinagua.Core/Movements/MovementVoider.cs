using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;
using Sinagua.Core.Users;

namespace Sinagua.Core.Movements;

public record VoidResult(bool Success, string? Error = null)
{
    public static VoidResult Fail(string error) => new(false, error);
}

/// <summary>
/// CDU23 en el equipo: anula un movimiento con motivo, también sin conexión. Queda en la cola
/// como operación "void"; el servidor la valida, la registra en la bitácora y recalcula.
/// </summary>
public class MovementVoider(IDbContextFactory<SinaguaDbContext> dbFactory, TimeProvider? time = null)
{
    public const int MinReasonLength = 5;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<VoidResult> VoidAsync<T>(UserSession session, Guid id, string? reason, CancellationToken ct = default)
        where T : VoidableMovement
    {
        if (session.Panel != Panels.Admin)
        {
            return VoidResult.Fail("Solo el administrador puede anular movimientos.");
        }

        reason = Registration.Clean(reason);
        if (reason.Length < MinReasonLength)
        {
            return VoidResult.Fail("El motivo de la anulación es obligatorio (mínimo 5 caracteres).");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var movement = await db.Set<T>().FindAsync([id], ct);
        if (movement is null)
        {
            return VoidResult.Fail("El movimiento no existe.");
        }
        if (movement.IsVoided)
        {
            return VoidResult.Fail("Este movimiento ya está anulado.");
        }

        movement.VoidedAt = _time.GetUtcNow();
        movement.VoidedBy = session.UserId;
        movement.VoidReason = reason;
        db.Record(movement, SyncOp.Void);
        await db.SaveChangesAsync(ct);

        return new VoidResult(true);
    }
}
