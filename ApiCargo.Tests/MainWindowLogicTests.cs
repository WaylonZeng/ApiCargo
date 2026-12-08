using ApiCargo.Models;

namespace ApiCargo.Tests;

public class MainWindowLogicTests
{
    [Fact]
    public void ShouldShowLockButton_RequiresFeatureEnabledAndPasswordHash()
    {
        var settings = new AppSettings
        {
            LockFeatureEnabled = true,
            LockPasswordHash = "hash"
        };

        Assert.True(MainWindowLogic.ShouldShowLockButton(settings));
        settings.LockPasswordHash = string.Empty;
        Assert.False(MainWindowLogic.ShouldShowLockButton(settings));
    }

    [Fact]
    public void GetCloseBehavior_UsesSavedPreferenceWhenDontAskAgainEnabled()
    {
        var settings = new AppSettings
        {
            CloseWindowDontAskAgain = true,
            CloseWindowAction = "Exit"
        };

        Assert.Equal("Exit", MainWindowLogic.GetCloseBehavior(settings));

        settings.CloseWindowAction = "MinimizeToTray";
        Assert.Equal("MinimizeToTray", MainWindowLogic.GetCloseBehavior(settings));
    }
}
