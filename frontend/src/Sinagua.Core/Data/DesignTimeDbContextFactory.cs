using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sinagua.Core.Data;

/// <summary>Solo para `dotnet ef migrations add`; la app crea el contexto con su propia ruta.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SinaguaDbContext>
{
    public SinaguaDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<SinaguaDbContext>().UseSqlite("Data Source=design.db").Options);
}
