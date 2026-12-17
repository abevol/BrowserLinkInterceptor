using System.Collections.Concurrent;
using BrowserLinkInterceptor.Services;
using Xunit;

namespace BrowserLinkInterceptor.Tests;

public class SingleInstanceCoordinatorTests
{
    [Fact]
    public async Task PrimaryReceivesMultipleLinks_FromSecondaryClients()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var mutexName = $@"Local\BrowserLinkInterceptor_TestMutex_{suffix}";
        var pipeName = $"BrowserLinkInterceptor_TestPipe_{suffix}";

        using var primary = new SingleInstanceCoordinator(mutexName, pipeName);
        Assert.True(primary.TryAcquirePrimary());

        using var secondary = new SingleInstanceCoordinator(mutexName, pipeName);
        Assert.False(secondary.TryAcquirePrimary());

        var received = new ConcurrentQueue<string?>();
        using var allReceived = new SemaphoreSlim(0, 3);

        primary.StartListening(url =>
        {
            received.Enqueue(url);
            allReceived.Release();
        });

        var url1 = "https://accounts.example.com/login?next=%2Fdashboard&token=abc123";
        var url2 = "http://127.0.0.1:9000/auth?code=测试中文&flag=true#done";

        Assert.True(await secondary.SendToPrimaryAsync(url1, TimeSpan.FromSeconds(3)));
        Assert.True(await secondary.SendToPrimaryAsync(url2, TimeSpan.FromSeconds(3)));
        Assert.True(await secondary.SendToPrimaryAsync(null, TimeSpan.FromSeconds(3)));

        for (var i = 0; i < 3; i++)
        {
            Assert.True(await allReceived.WaitAsync(TimeSpan.FromSeconds(3)));
        }

        var items = received.ToArray();
        Assert.Equal(3, items.Length);
        Assert.Equal(url1, items[0]);
        Assert.Equal(url2, items[1]);
        Assert.Null(items[2]);
    }
}
