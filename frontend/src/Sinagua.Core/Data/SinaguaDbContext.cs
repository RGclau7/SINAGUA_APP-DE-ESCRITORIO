using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Audit;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Entregas;
using Sinagua.Core.Gastos;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Padron;
using Sinagua.Core.Users;

namespace Sinagua.Core.Data;

/// <summary>
/// Base de datos local (SQLite). La app lee y escribe siempre aquí; la red solo la usa la sincronización.
/// </summary>
public class SinaguaDbContext(DbContextOptions<SinaguaDbContext> options) : DbContext(options)
{
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    public DbSet<LocalSetting> Settings => Set<LocalSetting>();

    public DbSet<LocalCredential> Credentials => Set<LocalCredential>();

    public DbSet<LocalUser> Users => Set<LocalUser>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<LocalVivienda> Viviendas => Set<LocalVivienda>();

    public DbSet<LocalFamilia> Familias => Set<LocalFamilia>();

    public DbSet<LocalHabitante> Habitantes => Set<LocalHabitante>();

    public DbSet<LocalCuota> Cuotas => Set<LocalCuota>();

    public DbSet<LocalPeriodo> Periodos => Set<LocalPeriodo>();

    public DbSet<LocalCargo> Cargos => Set<LocalCargo>();

    public DbSet<LocalAsignacion> Asignaciones => Set<LocalAsignacion>();

    public DbSet<LocalPago> Pagos => Set<LocalPago>();

    public DbSet<LocalAjustes> Ajustes => Set<LocalAjustes>();

    public DbSet<LocalCategoriaIngreso> CategoriasIngreso => Set<LocalCategoriaIngreso>();

    public DbSet<LocalIngreso> Ingresos => Set<LocalIngreso>();

    public DbSet<LocalGasto> Gastos => Set<LocalGasto>();

    public DbSet<LocalEntrega> Entregas => Set<LocalEntrega>();

    /// <summary>
    /// Registra una escritura de negocio: guarda el registro y encola su mutación.
    /// Ambas cosas se confirman juntas en el siguiente SaveChanges.
    /// </summary>
    public void Record(SyncableEntity entity, SyncOp op)
    {
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        switch (op)
        {
            case SyncOp.Create:
                Add(entity);
                break;
            case SyncOp.Update:
                Update(entity);
                break;
            case SyncOp.Void:
                // Solo cambian los campos de anulación; el movimiento sigue existiendo.
                Update(entity);
                break;
            case SyncOp.Delete:
                // Nada se borra físicamente: los módulos implementan la baja lógica en el propio registro.
                Update(entity);
                break;
        }

        Outbox.Add(new OutboxMessage
        {
            Entity = entity.SyncEntityName,
            EntityId = entity.Id,
            Op = op,
            PayloadJson = JsonSerializer.Serialize(entity, entity.GetType(), JsonDefaults.EntityPayload),
            Sequence = NextOutboxSequence(),
        });
    }

    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
        => (await Settings.FindAsync([key], ct))?.Value;

    public async Task SetSettingAsync(string key, string? value, CancellationToken ct = default)
    {
        var setting = await Settings.FindAsync([key], ct);
        if (setting is null)
        {
            Settings.Add(new LocalSetting { Key = key, Value = value });
        }
        else
        {
            setting.Value = value;
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LocalSetting>().HasKey(s => s.Key);

        modelBuilder.Entity<LocalUser>(b =>
        {
            b.HasKey(u => u.Id);
            b.HasIndex(u => u.Email).IsUnique();
            b.Ignore(u => u.PasswordHash);
        });

        // Padrón (M4). Sin llaves foráneas: los registros llegan del servidor en cualquier orden.
        modelBuilder.Entity<LocalVivienda>(b =>
        {
            b.HasKey(v => v.Id);
            b.HasIndex(v => v.AddressKey);
            b.Ignore(v => v.ConfirmDebt);
        });
        modelBuilder.Entity<LocalFamilia>(b =>
        {
            b.HasKey(f => f.Id);
            b.HasIndex(f => f.ViviendaId);
            b.Ignore(f => f.ConfirmDebt);
            b.Ignore(f => f.ResendPin);
        });
        modelBuilder.Entity<LocalHabitante>(b =>
        {
            b.HasKey(h => h.Id);
            b.HasIndex(h => h.FamiliaId);
            b.Ignore(h => h.ConfirmDebt);
        });

        // Cuotas y cargos (M5).
        modelBuilder.Entity<LocalCuota>(b =>
        {
            b.HasKey(c => c.Id);
            b.HasIndex(c => c.ValidFrom);
        });
        modelBuilder.Entity<LocalPeriodo>(b =>
        {
            b.HasKey(p => p.Id);
            b.HasIndex(p => new { p.Year, p.Month }).IsUnique();
        });
        modelBuilder.Entity<LocalCargo>(b =>
        {
            b.HasKey(c => c.Id);
            b.HasIndex(c => c.PeriodoId);
            b.HasIndex(c => c.FamiliaId);
        });

        // Asignaciones de viviendas a cobradores (M6).
        modelBuilder.Entity<LocalAsignacion>(b =>
        {
            b.HasKey(a => a.Id);
            b.HasIndex(a => new { a.CobradorId, a.EndsOn });
            b.HasIndex(a => a.ViviendaId);
        });

        // Pagos (M7); el detalle va como JSON en la misma fila.
        modelBuilder.Entity<LocalPago>(b =>
        {
            b.HasKey(p => p.Id);
            b.HasIndex(p => p.FamiliaId);
            b.HasIndex(p => p.Folio);
            b.Ignore(p => p.Lines);
        });

        modelBuilder.Entity<LocalAjustes>(b =>
        {
            b.HasKey(a => a.Id);
            b.Ignore(a => a.Cobradores);
            b.Ignore(a => a.Cuotas);
            b.Ignore(a => a.DiasPago);
        });

        // Ingresos extras (M8): categorías (fondos) y lo que entra a cada una.
        modelBuilder.Entity<LocalCategoriaIngreso>(b => b.HasKey(c => c.Id));
        modelBuilder.Entity<LocalIngreso>(b =>
        {
            b.HasKey(i => i.Id);
            b.HasIndex(i => i.CategoriaId);
        });

        // Gastos (M9): cada uno sale de un fondo (null = cuotas del agua).
        modelBuilder.Entity<LocalGasto>(b =>
        {
            b.HasKey(g => g.Id);
            b.HasIndex(g => g.FondoId);
            b.Ignore(g => g.TieneComprobante);
        });

        // Entregas (M10); los recibos y gastos que incluye van como JSON en la misma fila.
        modelBuilder.Entity<LocalEntrega>(b =>
        {
            b.HasKey(e => e.Id);
            b.HasIndex(e => e.CobradorId);
            b.Ignore(e => e.PagoIds);
            b.Ignore(e => e.GastoIds);
            b.Ignore(e => e.CobradoCents);
            b.Ignore(e => e.CashExpectedCents);
            b.Ignore(e => e.ReponerCents);
            b.Ignore(e => e.DifferenceCents);
        });

        modelBuilder.Entity<AuditEntry>(b =>
        {
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();
            b.HasIndex(a => a.CreatedAt);
            b.HasIndex(a => a.UserId);
            b.HasIndex(a => a.Category);
        });

        modelBuilder.Entity<LocalCredential>(b =>
        {
            b.HasKey(c => c.UserId);
            b.HasIndex(c => c.Email).IsUnique();
            b.Property(c => c.LockedUntil).HasConversion(
                v => v.HasValue ? v.Value.ToString("O") : null,
                v => v == null ? null : DateTimeOffset.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
        });

        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.HasKey(o => o.Id);
            b.HasIndex(o => new { o.Status, o.Sequence });
            b.Property(o => o.Op).HasConversion<string>();
            b.Property(o => o.Status).HasConversion<string>();
            // SQLite no ordena DateTimeOffset de forma nativa; se guarda como texto ISO.
            b.Property(o => o.OccurredAt).HasConversion(v => v.ToString("O"), v => DateTimeOffset.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    private long NextOutboxSequence()
    {
        // Orden de envío estable: lo ya guardado más lo pendiente en este contexto.
        var stored = Outbox.Max(o => (long?)o.Sequence) ?? 0;
        var tracked = ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity.Sequence)
            .DefaultIfEmpty(0)
            .Max();

        return Math.Max(stored, tracked) + 1;
    }
}
