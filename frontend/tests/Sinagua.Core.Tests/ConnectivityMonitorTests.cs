using Sinagua.Core.Connectivity;

namespace Sinagua.Core.Tests;

public class ConnectivityMonitorTests
{
    [Fact]
    public async Task Raises_event_only_when_status_changes()
    {
        var api = new FakeApi();
        await using var monitor = new ConnectivityMonitor(api);
        var events = new List<bool>();
        monitor.StatusChanged += (_, online) => events.Add(online);

        await monitor.CheckNowAsync();
        await monitor.CheckNowAsync();
        api.Offline = true;
        await monitor.CheckNowAsync();

        Assert.Equal([true, false], events);
        Assert.False(monitor.IsOnline);
    }
}
