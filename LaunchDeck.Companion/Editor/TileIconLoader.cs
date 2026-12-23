using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace LaunchDeck.Companion.Editor;

internal delegate Task<ImageSource?> LoadIcon(IconRequest request, CancellationToken cancellation);

/// <summary>
/// Loads icons for the tiles on screen. A tile only ever receives the icon it asked for last,
/// and tiles that leave the screen receive nothing. Use from one thread; the loading itself runs elsewhere.
/// </summary>
internal sealed class TileIconLoader
{
    private const int MaxParallelLoads = 4;

    private readonly LoadIcon _load;
    private readonly TimeSpan _editDelay;
    private readonly SemaphoreSlim _slots = new(MaxParallelLoads);
    private readonly Dictionary<TileViewModel, (IconRequest Request, CancellationTokenSource Cancellation)> _tiles = new();

    /// <param name="editDelay">Wait after an edit, so that typing a URL doesn't look up every prefix of it.</param>
    public TileIconLoader(LoadIcon load, TimeSpan editDelay)
    {
        _load = load;
        _editDelay = editDelay;
    }

    /// <summary>Loads the tile's icon unless it already has it or is loading it.</summary>
    public void Update(TileViewModel tile)
    {
        var request = tile.IconRequest;
        var delay = TimeSpan.Zero;
        if (_tiles.TryGetValue(tile, out var current))
        {
            if (current.Request == request) return;
            current.Cancellation.Cancel();
            delay = _editDelay;
        }

        var cancellation = new CancellationTokenSource();
        _tiles[tile] = (request, cancellation);
        _ = LoadAsync(tile, request, delay, cancellation.Token);
    }

    public void Remove(TileViewModel tile)
    {
        if (_tiles.Remove(tile, out var current))
            current.Cancellation.Cancel();
    }

    private async Task LoadAsync(TileViewModel tile, IconRequest request, TimeSpan delay, CancellationToken cancellation)
    {
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellation);

            ImageSource? icon;
            await _slots.WaitAsync(cancellation);
            try
            {
                icon = await _load(request, cancellation);
            }
            finally
            {
                _slots.Release();
            }

            if (!cancellation.IsCancellationRequested)
                tile.Icon = icon;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Write($"TileIconLoader: {ex.Message}");
            if (!cancellation.IsCancellationRequested)
                tile.Icon = null;
        }
    }
}
