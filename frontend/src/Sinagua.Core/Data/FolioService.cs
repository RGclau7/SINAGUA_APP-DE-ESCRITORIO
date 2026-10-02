using Microsoft.EntityFrameworkCore;

namespace Sinagua.Core.Data;

/// <summary>
/// Folios de recibo únicos aunque se emitan sin red: prefijo del equipo (asignado por el
/// servidor al registrarlo) + consecutivo local. Ej. E01-000123.
/// </summary>
public class FolioService(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    public async Task<string> NextAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var prefix = await db.GetSettingAsync(SettingKeys.ReceiptPrefix, ct)
            ?? throw new InvalidOperationException("El equipo aún no tiene prefijo de folio; debe sincronizar una vez con el servidor.");

        var current = long.Parse(await db.GetSettingAsync(SettingKeys.ReceiptCounter, ct) ?? "0");
        var next = current + 1;
        await db.SetSettingAsync(SettingKeys.ReceiptCounter, next.ToString(), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return $"{prefix}-{next:D6}";
    }
}
