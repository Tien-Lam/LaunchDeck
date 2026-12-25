using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>Everything an item's icon depends on. Equal requests give the same icon.</summary>
public sealed record IconRequest(LaunchItemType Type, string Path, string? CustomIcon);

/// <summary>Finds and decodes the icon the widget would show for an item.</summary>
internal static class IconSource
{
    /// <summary>Larger custom images are scaled down while decoding, so a photo can't use hundreds of megabytes.</summary>
    private const int MaxPixelSize = 256;

    private static readonly TimeSpan FaviconTimeout = TimeSpan.FromSeconds(10);

    // One lookup at a time per path. Two items can share an EXE or URL, and their lookups would
    // otherwise write the same cache file at once.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PathLocks = new();

    /// <summary>Returns a frozen image, or null to show the fallback badge.</summary>
    public static Task<ImageSource?> LoadAsync(IconRequest request, CancellationToken cancellation) =>
        Task.Run(async () =>
        {
            byte[]? data;
            var pathLock = PathLocks.GetOrAdd(request.Path, _ => new SemaphoreSlim(1));
            await pathLock.WaitAsync(cancellation);
            try
            {
                data = await ReadAsync(request, cancellation);
            }
            finally
            {
                pathLock.Release();
            }
            cancellation.ThrowIfCancellationRequested();
            return data == null ? null : Decode(data);
        }, cancellation);

    private static async Task<byte[]?> ReadAsync(IconRequest request, CancellationToken cancellation)
    {
        try
        {
            if (!string.IsNullOrEmpty(request.CustomIcon))
            {
                var (loaded, custom) = IconExtractor.LoadCustomIcon(request.CustomIcon!);
                if (loaded) return custom;
            }

            var cacheDir = IconExtractor.GetIconCacheDir();
            switch (request.Type)
            {
                case LaunchItemType.Exe:
                    var (extracted, exeIcon) = IconExtractor.ExtractFromExe(request.Path, cacheDir);
                    return extracted ? File.ReadAllBytes(exeIcon!) : null;

                case LaunchItemType.Url:
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                    {
                        timeout.CancelAfter(FaviconTimeout);
                        var (fetched, favicon) = await IconExtractor.FetchFaviconAsync(request.Path, cacheDir, timeout.Token);
                        return fetched ? File.ReadAllBytes(favicon!) : null;
                    }

                case LaunchItemType.Store:
                    const string prefix = @"shell:AppsFolder\";
                    if (!request.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
                    var (found, storeIcon) = IconExtractor.ExtractStoreAppIcon(request.Path[prefix.Length..]);
                    return found ? storeIcon : null;

                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static ImageSource? Decode(byte[] data)
    {
        try
        {
            var size = BitmapDecoder.Create(
                new MemoryStream(data), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            // Setting only the longer side keeps the proportions.
            if (size.PixelWidth >= size.PixelHeight && size.PixelWidth > MaxPixelSize)
                image.DecodePixelWidth = MaxPixelSize;
            else if (size.PixelHeight > MaxPixelSize)
                image.DecodePixelHeight = MaxPixelSize;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            // Codecs report damaged files with many exception types. The badge is shown instead.
            Log.Write($"IconSource: could not decode icon — {Log.Describe(ex)}");
            return null;
        }
    }
}
