namespace LaunchDeck.Shared;

/// <summary>Decides whether Game Bar or the companion launches an item.</summary>
public static class LaunchRoute
{
    /// <summary>
    /// True if Game Bar should be asked first to launch an item of this lowercase type.
    /// The companion launches everything else, and whatever Game Bar does not launch.
    /// </summary>
    public static bool PrefersGameBar(string type, string? args, bool focusLaunchedApps)
    {
        // Only the companion can bring the launched app to the front.
        if (focusLaunchedApps)
            return false;

        return type switch
        {
            "url" => true,
            // A URI cannot carry the arguments.
            "exe" => string.IsNullOrWhiteSpace(args),
            // Game Bar does nothing with a shell:AppsFolder path.
            _ => false
        };
    }
}
