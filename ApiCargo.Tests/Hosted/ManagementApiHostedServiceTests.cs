using ApiCargo.Services.Hosted;

namespace ApiCargo.Tests.Hosted;

public class ManagementApiHostedServiceTests
{
    [Fact]
    public async Task StartAsync_AndStopAsync_ForwardToUnderlyingHost()
    {
        var events = new List<string>();
        var service = new ManagementApiHostedService(
            startAsync: () =>
            {
                events.Add("start");
                return Task.CompletedTask;
            },
            stopAsync: () =>
            {
                events.Add("stop");
                return Task.CompletedTask;
            });

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(["start", "stop"], events);
    }
}
