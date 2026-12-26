using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace LaunchDeck.Companion;

public record StoreAppInfo(string Name, string Aumid, string? IconPath);

public static class StoreAppEnumerator
{
    public static List<StoreAppInfo> GetInstalledApps()
    {
        var pm = new PackageManager();
        var packages = pm.FindPackagesForUser("");
        var apps = new List<StoreAppInfo>();

        foreach (var package in packages)
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage)
                    continue;

                if (package.SignatureKind == PackageSignatureKind.System)
                    continue;

                var installPath = package.InstalledLocation.Path;
                var manifestPath = Path.Combine(installPath, "AppxManifest.xml");
                if (!File.Exists(manifestPath))
                    continue;

                var doc = XDocument.Load(manifestPath);
                var packageName = package.DisplayName;
                if (string.IsNullOrEmpty(packageName) || packageName.StartsWith("ms-resource:"))
                    packageName = package.Id.Name;

                var entries = ReadApps(doc);
                var names = entries.Count > 1 ? GetAppNames(package) : null;
                foreach (var entry in entries)
                {
                    var aumid = $"{package.Id.FamilyName}!{entry.Id}";
                    var name = entries.Count == 1 ? packageName
                        : names!.TryGetValue(aumid, out var appName) ? appName
                        : $"{packageName} ({entry.Id})";
                    var iconPath = entry.Logo == null ? null : ResolveLogoPath(installPath, entry.Logo);
                    apps.Add(new StoreAppInfo(name, aumid, iconPath));
                }
            }
            catch
            {
                // Skip packages that can't be read (permission issues, etc.)
            }
        }

        return apps
            .GroupBy(a => a.Aumid, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The apps in a package manifest that Windows shows in the Start menu. The others can't be opened by themselves.</summary>
    internal static List<(string Id, string? Logo)> ReadApps(XDocument manifest) =>
        GetApplications(manifest)
            .Where(app => !string.IsNullOrEmpty(app.Attribute("Id")?.Value) &&
                          !string.Equals(GetVisualElements(app)?.Attribute("AppListEntry")?.Value, "none", StringComparison.OrdinalIgnoreCase))
            .Select(app => (app.Attribute("Id")!.Value, GetLogo(manifest, app)))
            .ToList();

    /// <summary>The logo of one app in a package manifest, or of the first one if it has no such app.</summary>
    internal static string? GetLogo(XDocument manifest, string appId)
    {
        var apps = GetApplications(manifest).ToList();
        var app = apps.FirstOrDefault(a => string.Equals(a.Attribute("Id")?.Value, appId, StringComparison.OrdinalIgnoreCase));
        return GetLogo(manifest, app ?? apps.FirstOrDefault());
    }

    private static string? GetLogo(XDocument manifest, XElement? app)
    {
        var logo = GetVisualElements(app)?.Attribute("Square44x44Logo")?.Value
            ?? manifest.Descendants().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;
        return string.IsNullOrEmpty(logo) ? null : logo;
    }

    private static IEnumerable<XElement> GetApplications(XDocument manifest) =>
        manifest.Descendants().Where(e => e.Name.LocalName == "Application");

    /// <summary>In a namespace that depends on the Windows version the package is for.</summary>
    private static XElement? GetVisualElements(XElement? app) =>
        app?.Elements().FirstOrDefault(e => e.Name.LocalName == "VisualElements");

    /// <summary>Names by AUMID. The manifest usually has only references to them.</summary>
    private static Dictionary<string, string> GetAppNames(Package package)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in package.GetAppListEntries())
            {
                if (!string.IsNullOrWhiteSpace(entry.DisplayInfo.DisplayName))
                    names[entry.AppUserModelId] = entry.DisplayInfo.DisplayName;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"StoreAppEnumerator: no app names — {Log.Describe(ex)}");
        }
        return names;
    }

    internal static string? ResolveLogoPath(string installPath, string logoRelative)
    {
        var fullPath = Path.Combine(installPath, logoRelative);

        if (File.Exists(fullPath))
            return fullPath;

        var dir = Path.GetDirectoryName(fullPath);
        var baseName = Path.GetFileNameWithoutExtension(fullPath);
        var ext = Path.GetExtension(fullPath);

        if (dir == null) return null;

        string[] qualifiers = {
            ".targetsize-48", ".targetsize-32", ".targetsize-24",
            ".scale-200", ".scale-150", ".scale-100"
        };

        foreach (var qualifier in qualifiers)
        {
            var qualified = Path.Combine(dir, $"{baseName}{qualifier}{ext}");
            if (File.Exists(qualified))
                return qualified;
        }

        if (Directory.Exists(dir))
        {
            var candidates = Directory.GetFiles(dir, $"{baseName}*{ext}");
            if (candidates.Length > 0)
                return candidates[0];
        }

        return null;
    }

    public static string? GetPackageFamilyName(string aumid)
    {
        var exclamationIndex = aumid.IndexOf('!');
        if (exclamationIndex < 0) return null;
        return aumid[..exclamationIndex];
    }
}
