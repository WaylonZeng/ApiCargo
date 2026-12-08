using ApiCargo.Services;

namespace ApiCargo.Tests;

public class LockStateServiceTests
{
    [Fact]
    public void StartsUnlocked()
    {
        var service = new LockStateService();

        Assert.False(service.IsLocked);
    }

    [Fact]
    public void SetLocked_RaisesEventOnlyWhenStateChanges()
    {
        var service = new LockStateService();
        var eventCount = 0;

        service.LockStateChanged += (_, _) => eventCount++;

        service.SetLocked(true);
        service.SetLocked(true);
        service.SetLocked(false);

        Assert.False(service.IsLocked);
        Assert.Equal(2, eventCount);
    }
}
