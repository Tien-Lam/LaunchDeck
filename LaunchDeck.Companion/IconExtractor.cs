using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using LaunchDeck.Shared;
using Windows.Management.Deployment;

namespace LaunchDeck.Companion;

public static class IconExtractor
{
    private static readonly HttpClient HttpClient = new(new HttpClientHandler { MaxConnectionsPerServer = 8 });
    /// <summary>Larger custom images are scaled down, so that the widget doesn't receive and keep a whole photo per tile.</summary>
    internal const int MaxCustomIconSize = 256;

    private const int MaxUnknownImageBytes = 1024 * 1024;

    private static readonly string[] SupportedImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".ico" };

    /// <summary>Domains reserved for private networks.</summary>
    private static readonly string[] PrivateDomains =
        { ".local", ".localhost", ".internal", ".intranet", ".corp", ".home", ".lan", ".home.arpa" };

    public static string GetCacheFileName(string inputPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(inputPath));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant() + ".png";
    }

    public static string GetIconCacheDir()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "LaunchDeck", "icons");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static (bool Success, string? IconPath) ExtractFromExe(string exePath, string cacheDir)
    {
        try
        {
            if (!File.Exists(exePath))
                return (false, null);

            var cacheFile = Path.Combine(cacheDir, GetCacheFileName(exePath));

            if (File.Exists(cacheFile))
            {
                var cacheTime = File.GetLastWriteTimeUtc(cacheFile);
                var exeTime = File.GetLastWriteTimeUtc(exePath);
                if (cacheTime >= exeTime)
                    return (true, cacheFile);
            }

            using var bitmap = NativeMethods.ExtractIcon(exePath);
            if (bitmap == null)
                return (false, null);

            WriteToCache(cacheFile, ToPng(bitmap));
            return (true, cacheFile);
        }
        catch (Exception)
        {
            return (false, null);
        }
    }

    public static string GetFaviconUrl(string url)
    {
        var uri = new Uri(url);
        return $"https://www.google.com/s2/favicons?domain={uri.Host}&sz=64";
    }

    /// <summary>
    /// Whether a site can have a public favicon. The names of private servers and other apps' links must not be
    /// sent to the favicon service, which couldn't find an icon for them anyway.
    /// </summary>
    internal static bool HasPublicHost(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps ||
            uri.HostNameType != UriHostNameType.Dns)
            return false;

        var host = uri.Host.TrimEnd('.');
        return host.Contains('.') &&
            !PrivateDomains.Any(domain => host.EndsWith(domain, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<(bool Success, string? IconPath)> FetchFaviconAsync(
        string url, string cacheDir, CancellationToken cancellation = default)
    {
        try
        {
            if (!HasPublicHost(url))
                return (false, null);

            var cacheFile = Path.Combine(cacheDir, GetCacheFileName(url));
            if (File.Exists(cacheFile))
            {
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile);
                if (age.TotalDays < 7)
                    return (true, cacheFile);
            }

            var faviconUrl = GetFaviconUrl(url);
            var bytes = await HttpClient.GetByteArrayAsync(faviconUrl, cancellation);
            WriteToCache(cacheFile, bytes);
            return (true, cacheFile);
        }
        catch (Exception)
        {
            return (false, null);
        }
    }

    /// <summary>
    /// Writes a complete file or none, so that an interrupted write isn't used as an icon later. Two lookups of the
    /// same icon can also finish at once.
    /// </summary>
    private static void WriteToCache(string cacheFile, byte[] data)
    {
        var tempFile = $"{cacheFile}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempFile, data);
            ConfigLoader.ReplaceFile(tempFile, cacheFile);
        }
        catch (IOException) when (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < TimeSpan.FromMinutes(1))
        {
            // Another lookup of the same icon has just written it, and is reading it.
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    private static Image? OpenImage(Stream stream)
    {
        try
        {
            return Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static byte[] ToPng(Image image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    public static (bool Success, byte[]? Data) LoadCustomIcon(string path)
    {
        try
        {
            if (!File.Exists(path))
                return (false, null);

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(SupportedImageExtensions, ext) < 0)
                return (false, null);

            if (ext == ".ico")
            {
                using var icon = new Icon(path);
                using var bitmap = icon.ToBitmap();
                return (true, ToPng(bitmap));
            }

            // Reads only the size at first, not the pixels.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var image = OpenImage(stream);
            if (image == null)
                // Another format under this name. The widget may still have a decoder for it.
                return ext == ".png" && stream.Length <= MaxUnknownImageBytes ? (true, File.ReadAllBytes(path)) : (false, null);

            var scale = (double)MaxCustomIconSize / Math.Max(image.Width, image.Height);
            if (scale >= 1)
                return (true, ext == ".png" ? File.ReadAllBytes(path) : ToPng(image));

            using var smaller = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
            using (var graphics = Graphics.FromImage(smaller))
            using (var attributes = new ImageAttributes())
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Otherwise the edges are blended with transparent pixels.
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                graphics.DrawImage(image, new Rectangle(0, 0, smaller.Width, smaller.Height),
                    0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
            }
            return (true, ToPng(smaller));
        }
        catch
        {
            return (false, null);
        }
    }

    public static (bool Success, byte[]? Data) ExtractStoreAppIcon(string aumid)
    {
        try
        {
            var pfn = StoreAppEnumerator.GetPackageFamilyName(aumid);
            if (pfn == null)
                return (false, null);

            var pm = new PackageManager();
            var packages = pm.FindPackagesForUser("", pfn);
            var package = packages.FirstOrDefault();
            if (package == null)
                return (false, null);

            var installPath = package.InstalledLocation.Path;
            var manifestPath = Path.Combine(installPath, "AppxManifest.xml");
            if (!File.Exists(manifestPath))
                return (false, null);

            var doc = XDocument.Load(manifestPath);
            var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;
            var uapNs = doc.Root?.GetNamespaceOfPrefix("uap")
                ?? XNamespace.Get("http://schemas.microsoft.com/appx/manifest/uap/windows10");

            var visualElements = doc.Descendants(uapNs + "VisualElements").FirstOrDefault();
            var logoRelative = visualElements?.Attribute("Square44x44Logo")?.Value
                ?? doc.Descendants(ns + "Logo").FirstOrDefault()?.Value;

            if (string.IsNullOrEmpty(logoRelative))
                return (false, null);

            var iconPath = StoreAppEnumerator.ResolveLogoPath(installPath, logoRelative!);
            if (iconPath == null || !File.Exists(iconPath))
                return (false, null);

            return (true, File.ReadAllBytes(iconPath));
        }
        catch
        {
            return (false, null);
        }
    }
}
