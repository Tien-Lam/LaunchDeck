using LaunchDeck.Shared;
using Xunit;

namespace LaunchDeck.Tests;

public class LaunchRouteTests
{
    [Theory]
    [InlineData("url", null, true)]
    [InlineData("exe", null, true)]
    [InlineData("exe", " ", true)]
    [InlineData("exe", "--fullscreen", false)]
    [InlineData("store", null, false)]
    public void PrefersGameBar_FocusOff_OnlyForItemsGameBarCanLaunch(
        string type, string? args, bool expected)
    {
        Assert.Equal(expected, LaunchRoute.PrefersGameBar(type, args, focusLaunchedApps: false));
    }

    [Theory]
    [InlineData("url")]
    [InlineData("exe")]
    [InlineData("store")]
    public void PrefersGameBar_FocusOn_LeavesEveryItemToTheCompanion(string type)
    {
        Assert.False(LaunchRoute.PrefersGameBar(type, null, focusLaunchedApps: true));
    }
}
