using Avalonia.Headless.XUnit;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class BitacoraTests
{
    public static async Task SeedAsync(TestDb db, int count = 3)
    {
        await using var ctx = db.CreateDbContext();
        var people = new[] { (Guid.NewGuid(), "Ana López"), (Guid.NewGuid(), "José Ruiz") };
        var actions = new[]
        {
            ("auth.login", "Inició sesión", "acceso"),
            ("user.created", "Registró un usuario", "usuarios"),
            ("movement.voided", "Anuló un movimiento", "anulaciones"),
            ("auth.failed", "Intento de acceso fallido", "acceso"),
            ("user.updated", "Modificó un usuario", "usuarios"),
        };
        for (var i = 1; i <= count; i++)
        {
            var (action, label, category) = actions[i % actions.Length];
            var (id, name) = people[i % people.Length];
            ctx.AuditEntries.Add(new AuditEntry
            {
                Id = i,
                CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-i * 37).ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Action = action,
                Label = label,
                Category = category,
                Entity = action == "movement.voided" ? "pagos" : action.StartsWith("auth") ? null : "users",
                EntityId = Guid.NewGuid().ToString(),
                UserId = id,
                UserName = name,
                DataJson = action switch
                {
                    "movement.voided" => """{"reason":"Recibo duplicado"}""",
                    "user.created" => """{"name":"Lupita Hernández","role":"cobrador","email":"lupita@sanisidro.mx"}""",
                    "auth.failed" => """{"attempt":2}""",
                    "user.updated" => """{"name":"Lupita Hernández","changes":{"phone":{"from":"4151112233","to":"4159998877"},"address":{"from":"Calle del Pozo 3","to":"Av. Hidalgo 12, San Isidro"},"role":{"from":"cobrador","to":"administrador"}}}""",
                    _ => null,
                },
                Hash = new string('a', 64),
            });
        }
        await ctx.SaveChangesAsync();
    }

    [AvaloniaFact]
    public async Task Shows_log_filters_and_details_without_plus_button()
    {
        using var db = new TestDb();
        await SeedAsync(db, 6);
        var admin = new UserSession(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
        var vm = new BitacoraViewModel(new AuditQuery(db), admin, new SyncService(db, new FakeApi(), []));
        await vm.RefreshAsync();

        Assert.Equal(6, vm.Rows.Count);
        Assert.Null(vm.EmptyMessage);

        vm.CategoryFilter = vm.Categories.First(c => c.Value == "anulaciones");
        await vm.RefreshAsync();
        Assert.Single(vm.Rows); // con 5 tipos, solo el registro 2 de 6 es anulación
        Assert.All(vm.Rows, r => Assert.True(r.IsVoid));
        var row = vm.Rows[0];

        vm.Selected = row;
        Assert.True(vm.IsDetailOpen);
        Assert.Equal("Ana López anuló un cobro.", row.Sentence);
        Assert.Contains("Motivo: «Recibo duplicado».", row.Notes);
        Assert.Contains("Recibo duplicado", vm.DetailJson); // en "Detalles técnicos"
        vm.CloseDetailCommand.Execute(null);
        Assert.False(vm.IsDetailOpen);

        vm.FromDate = DateOnly.FromDateTime(DateTime.Today.AddYears(1));
        await vm.RefreshAsync();
        Assert.Empty(vm.Rows);
        Assert.Equal("No hay registros para los filtros elegidos.", vm.EmptyMessage);

        vm.ClearFiltersCommand.Execute(null);
        await vm.RefreshAsync();
        Assert.Equal(6, vm.Rows.Count);
    }
}
