using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Data;

namespace Sinagua.Core.Tests;

/// <summary>Entidad de ejemplo; los módulos reales (pagos, viviendas...) llegan en M4+.</summary>
public class Nota : SyncableEntity
{
    public string Texto { get; set; } = "";

    public decimal Monto { get; set; }

    public override string SyncEntityName => "notas";
}

public class TestDbContext(DbContextOptions<SinaguaDbContext> options) : SinaguaDbContext(options)
{
    public DbSet<Nota> Notas => Set<Nota>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Nota>().HasKey(n => n.Id);
    }
}

/// <summary>SQLite en memoria compartida por todos los contextos de una prueba.</summary>
public sealed class TestDb : IDbContextFactory<SinaguaDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<SinaguaDbContext> _options;

    public TestDb()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SinaguaDbContext>().UseSqlite(_connection).Options;
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public SinaguaDbContext CreateDbContext() => new TestDbContext(_options);

    public TestDbContext CreateTestContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}
