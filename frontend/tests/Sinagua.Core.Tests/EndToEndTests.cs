using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;

namespace Sinagua.Core.Tests;

/// <summary>
/// Contra la API real. Solo corre si se definen SINAGUA_E2E_URL (ej. http://localhost:8081/api/v1/)
/// y SINAGUA_E2E_TOKEN (token de Sanctum); si no, pasa sin hacer nada.
/// </summary>
public class EndToEndTests
{
    [Fact]
    public async Task Sync_cycle_against_real_api()
    {
        var url = Environment.GetEnvironmentVariable("SINAGUA_E2E_URL");
        var token = Environment.GetEnvironmentVariable("SINAGUA_E2E_TOKEN");
        if (url is null || token is null)
        {
            return;
        }

        using var testDb = new TestDb();
        var api = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, new InMemoryTokenStore { Token = token });
        var sync = new SyncService(testDb, api, []);

        Assert.Equal("ok", (await api.HealthAsync()).Status);

        await using (var db = testDb.CreateTestContext())
        {
            db.Record(new Nota { Texto = "e2e", Monto = 10m }, SyncOp.Create);
            await db.SaveChangesAsync();
        }

        var report = await sync.RunOnceAsync();

        // Ninguna entidad de negocio está registrada todavía en el servidor: se rechaza y queda en bitácora.
        Assert.Equal(SyncState.Idle, report.State);
        Assert.Equal(1, report.Rejected);
        await using var check = testDb.CreateDbContext();
        Assert.Equal("entity_not_supported", (await check.Outbox.SingleAsync()).RejectionCode);
        Assert.Matches(@"^E\d{2,}$", await check.GetSettingAsync(SettingKeys.ReceiptPrefix));
    }
}
