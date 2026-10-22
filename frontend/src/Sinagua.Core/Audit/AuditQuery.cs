using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Data;

namespace Sinagua.Core.Audit;

public record AuditFilter(Guid? UserId = null, string? Category = null, DateOnly? From = null, DateOnly? To = null);

public record AuditPage(IReadOnlyList<AuditEntry> Entries, int Page, int TotalPages, int Total);

public record AuditUser(Guid Id, string Name);

/// <summary>CDU24: consulta de la bitácora en el equipo, con filtros y páginas de 20.</summary>
public class AuditQuery(IDbContextFactory<SinaguaDbContext> dbFactory)
{
    public const int PageSize = 20;

    /// <summary>Tipos de movimiento para filtrar (los mismos que el servidor).</summary>
    public static readonly IReadOnlyDictionary<string, string> Categories = new Dictionary<string, string>
    {
        ["acceso"] = "Accesos",
        ["usuarios"] = "Usuarios",
        ["padrón"] = "Registro",
        ["cuotas"] = "Cuotas y cargos",
        ["cobranza"] = "Cobranza",
        ["ingresos"] = "Ingresos extras",
        ["gastos"] = "Gastos",
        ["entregas"] = "Entregas",
        ["cobradores"] = "Cobradores",
        ["anulaciones"] = "Anulaciones",
        ["sincronización"] = "Sincronización",
        ["equipos"] = "Equipos",
        ["comunidad"] = "Comunidad",
    };

    public async Task<AuditPage> SearchAsync(UserSession session, AuditFilter filter, int page = 1, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var query = db.AuditEntries.AsQueryable();
        if (filter.UserId is { } user)
        {
            query = query.Where(a => a.UserId == user);
        }
        if (!string.IsNullOrEmpty(filter.Category))
        {
            query = query.Where(a => a.Category == filter.Category);
        }
        // Las fechas se guardan como texto ISO en UTC, que se ordena igual que la fecha.
        if (filter.From is { } from)
        {
            var start = ToUtcText(from.ToDateTime(TimeOnly.MinValue));
            query = query.Where(a => string.Compare(a.CreatedAt, start) >= 0);
        }
        if (filter.To is { } to)
        {
            var end = ToUtcText(to.AddDays(1).ToDateTime(TimeOnly.MinValue));
            query = query.Where(a => string.Compare(a.CreatedAt, end) < 0);
        }

        var total = await query.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var entries = await query.OrderByDescending(a => a.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);

        return new AuditPage(entries, page, totalPages, total);
    }

    /// <summary>Personas que aparecen en la bitácora (para el filtro por usuario).</summary>
    public async Task<IReadOnlyList<AuditUser>> UsersAsync(UserSession session, CancellationToken ct = default)
    {
        EnsureAdmin(session);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.AuditEntries
            .Where(a => a.UserId != null && a.UserName != null)
            .Select(a => new { a.UserId, a.UserName })
            .Distinct()
            .ToListAsync(ct);

        return rows.GroupBy(r => r.UserId!.Value).Select(g => new AuditUser(g.Key, g.First().UserName!)).OrderBy(u => u.Name).ToList();
    }

    /// <summary>Nombres conocidos por id (usuarios del equipo y quienes aparecen en la bitácora).</summary>
    public async Task<IReadOnlyDictionary<string, string>> KnownNamesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in await db.Users.Select(u => new { u.Id, u.Name }).ToListAsync(ct))
        {
            names[user.Id.ToString()] = user.Name;
        }
        foreach (var entry in await db.AuditEntries.Where(a => a.UserId != null && a.UserName != null)
                     .Select(a => new { a.UserId, a.UserName }).Distinct().ToListAsync(ct))
        {
            names.TryAdd(entry.UserId!.Value.ToString(), entry.UserName!);
        }

        return names;
    }

    /// <summary>Las fechas del filtro son del día local del equipo.</summary>
    private static string ToUtcText(DateTime local)
        => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static void EnsureAdmin(UserSession session)
    {
        if (session.Panel != Panels.Admin)
        {
            throw new UnauthorizedAccessException("Solo el administrador consulta la bitácora.");
        }
    }
}
