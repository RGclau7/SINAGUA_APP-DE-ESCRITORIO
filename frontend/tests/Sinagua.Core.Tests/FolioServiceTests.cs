using Sinagua.Core.Data;

namespace Sinagua.Core.Tests;

public class FolioServiceTests
{
    [Fact]
    public async Task Requires_device_prefix()
    {
        using var testDb = new TestDb();
        var folios = new FolioService(testDb);

        await Assert.ThrowsAsync<InvalidOperationException>(() => folios.NextAsync());
    }

    [Fact]
    public async Task Generates_consecutive_folios_with_device_prefix()
    {
        using var testDb = new TestDb();
        await using (var db = testDb.CreateDbContext())
        {
            await db.SetSettingAsync(SettingKeys.ReceiptPrefix, "E01");
            await db.SaveChangesAsync();
        }
        var folios = new FolioService(testDb);

        Assert.Equal("E01-000001", await folios.NextAsync());
        Assert.Equal("E01-000002", await folios.NextAsync());
    }
}
