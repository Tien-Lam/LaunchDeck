using System.Xml.Linq;
using LaunchDeck.Companion;
using Xunit;

namespace LaunchDeck.Tests;

public class StoreAppEnumeratorTests
{
    [Fact]
    public void GetInstalledApps_ReturnsNonEmptyList()
    {
        var apps = StoreAppEnumerator.GetInstalledApps();
        Assert.NotEmpty(apps);
    }

    [Fact]
    public void GetInstalledApps_AllAppsHaveNameAndAumid()
    {
        var apps = StoreAppEnumerator.GetInstalledApps();
        foreach (var app in apps)
        {
            Assert.False(string.IsNullOrEmpty(app.Name), $"App with AUMID '{app.Aumid}' has no name");
            Assert.False(string.IsNullOrEmpty(app.Aumid), $"App '{app.Name}' has no AUMID");
            Assert.Contains("!", app.Aumid);
        }
    }

    [Fact]
    public void GetInstalledApps_ExcludesFrameworkPackages()
    {
        var apps = StoreAppEnumerator.GetInstalledApps();
        foreach (var app in apps)
        {
            Assert.DoesNotContain("Microsoft.NET", app.Aumid);
            Assert.DoesNotContain("Microsoft.VCLibs", app.Aumid);
        }
    }

    [Fact]
    public void GetInstalledApps_IsSortedByName()
    {
        var apps = StoreAppEnumerator.GetInstalledApps();
        for (int i = 1; i < apps.Count; i++)
        {
            Assert.True(
                string.Compare(apps[i - 1].Name, apps[i].Name, StringComparison.OrdinalIgnoreCase) <= 0,
                $"'{apps[i - 1].Name}' should come before '{apps[i].Name}'");
        }
    }

    [Fact]
    public void GetInstalledApps_ContainsKnownApp()
    {
        var apps = StoreAppEnumerator.GetInstalledApps();
        // At least one Microsoft app should exist on any Windows machine
        Assert.Contains(apps, a =>
            a.Aumid.Contains("Microsoft", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParseAumid_ExtractsPackageFamilyName()
    {
        var pfn = StoreAppEnumerator.GetPackageFamilyName(
            "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify");
        Assert.Equal("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", pfn);
    }

    [Fact]
    public void ParseAumid_InvalidFormat_ReturnsNull()
    {
        var pfn = StoreAppEnumerator.GetPackageFamilyName("no-exclamation-mark");
        Assert.Null(pfn);
    }

    private static readonly XDocument TwoApps = XDocument.Parse("""
        <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
          <Properties><Logo>package.png</Logo></Properties>
          <Applications>
            <Application Id="Helper"><uap:VisualElements AppListEntry="none" Square44x44Logo="helper.png"/></Application>
            <Application Id="Mail"><uap:VisualElements Square44x44Logo="mail.png"/></Application>
            <Application Id="Calendar"><uap:VisualElements AppListEntry="default" Square44x44Logo="calendar.png"/></Application>
            <Application Id="Plain"><uap:VisualElements/></Application>
          </Applications>
        </Package>
        """);

    // Prevents: only the first app of a package being listed, which can be a hidden helper that doesn't open.
    [Fact]
    public void ReadApps_ListsEachVisibleAppWithItsLogo() =>
        Assert.Equal([("Mail", "mail.png"), ("Calendar", "calendar.png"), ("Plain", "package.png")], StoreAppEnumerator.ReadApps(TwoApps));

    // Prevents: every tile of a package showing the first app's icon.
    [Theory]
    [InlineData("Calendar", "calendar.png")]
    [InlineData("calendar", "calendar.png")]
    [InlineData("Missing", "helper.png")]
    public void GetLogo_IsTheOneOfThatApp(string appId, string expected) =>
        Assert.Equal(expected, StoreAppEnumerator.GetLogo(TwoApps, appId));
}
