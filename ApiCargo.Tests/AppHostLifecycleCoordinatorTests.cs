using ApiCargo.Services;

namespace ApiCargo.Tests;

public class AppHostLifecycleCoordinatorTests
{
    [Fact]
    public async Task StartAllAsync_StartsInOrder_AndStopAllAsync_StopsInReverseOrder()
    {
        var events = new List<string>();
        var coordinator = new AppHostLifecycleCoordinator(
            [
                new AppHostLifecycleEntry(
                    "management",
                    () =>
                    {
                        events.Add("start:management");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:management");
                        return Task.CompletedTask;
                    }),
                new AppHostLifecycleEntry(
                    "agenthub",
                    () =>
                    {
                        events.Add("start:agenthub");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:agenthub");
                        return Task.CompletedTask;
                    })
            ]);

        await coordinator.StartAllAsync();
        await coordinator.StopAllAsync();

        Assert.Equal(
            [
                "start:management",
                "start:agenthub",
                "stop:agenthub",
                "stop:management"
            ],
            events);
    }

    [Fact]
    public async Task StartAllAsync_LogsAndContinues_WhenHostStartFails()
    {
        var events = new List<string>();
        var logs = new List<string>();
        var coordinator = new AppHostLifecycleCoordinator(
            [
                new AppHostLifecycleEntry(
                    "management",
                    () =>
                    {
                        events.Add("start:management");
                        throw new InvalidOperationException("boom");
                    },
                    () =>
                    {
                        events.Add("stop:management");
                        return Task.CompletedTask;
                    }),
                new AppHostLifecycleEntry(
                    "agenthub",
                    () =>
                    {
                        events.Add("start:agenthub");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:agenthub");
                        return Task.CompletedTask;
                    })
            ],
            (hostName, stage, exception) => logs.Add($"{stage}:{hostName}:{exception?.Message}"));

        await coordinator.StartAllAsync();
        await coordinator.StopAllAsync();

        Assert.Equal(
            [
                "start:management",
                "start:agenthub",
                "stop:agenthub"
            ],
            events);
        Assert.Contains("start:management:boom", logs);
    }

    [Fact]
    public async Task StopAllAsync_LogsAndContinues_WhenHostStopFails()
    {
        var events = new List<string>();
        var logs = new List<string>();
        var coordinator = new AppHostLifecycleCoordinator(
            [
                new AppHostLifecycleEntry(
                    "management",
                    () =>
                    {
                        events.Add("start:management");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:management");
                        throw new InvalidOperationException("stop-boom");
                    }),
                new AppHostLifecycleEntry(
                    "agenthub",
                    () =>
                    {
                        events.Add("start:agenthub");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:agenthub");
                        return Task.CompletedTask;
                    })
            ],
            (hostName, stage, exception) => logs.Add($"{stage}:{hostName}:{exception?.Message}"));

        await coordinator.StartAllAsync();
        await coordinator.StopAllAsync();

        Assert.Equal(
            [
                "start:management",
                "start:agenthub",
                "stop:agenthub",
                "stop:management"
            ],
            events);
        Assert.Contains("stop:management:stop-boom", logs);
    }

    [Fact]
    public async Task StartAllAsync_IgnoresRepeatedCalls_AfterSuccessfulStart()
    {
        var events = new List<string>();
        var coordinator = new AppHostLifecycleCoordinator(
            [
                new AppHostLifecycleEntry(
                    "management",
                    () =>
                    {
                        events.Add("start:management");
                        return Task.CompletedTask;
                    },
                    () =>
                    {
                        events.Add("stop:management");
                        return Task.CompletedTask;
                    })
            ]);

        await coordinator.StartAllAsync();
        await coordinator.StartAllAsync();
        await coordinator.StopAllAsync();

        Assert.Equal(
            [
                "start:management",
                "stop:management"
            ],
            events);
    }
}
