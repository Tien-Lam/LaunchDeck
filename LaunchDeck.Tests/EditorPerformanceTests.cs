using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Keeps a config far larger than a real one (20 pages of 100 items) quick to edit.</summary>
public sealed class EditorPerformanceTests : IDisposable
{
    /// <summary>Half of the 100 ms that still feels immediate, which leaves the rest for drawing.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(50);

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-speed-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Actions => new(AllActions.Keys);

    private static readonly Dictionary<string, Action<EditorViewModel, int>> AllActions = new()
    {
        ["type a letter"] = (vm, i) => vm.Tiles[0].Name += i,
        // A different place each time, because pointer moves within one place are ignored.
        ["drag over a tile"] = (vm, i) => vm.DragTo(vm.Tiles[0], vm.Tiles[^(i + 1)].X + 1, vm.Tiles[^(i + 1)].Y + 1),
        ["move a tile to a page"] = (vm, _) => { vm.SelectedTile = vm.Tiles[0]; vm.MoveToPageCommand.Execute(vm.Pages[1]); },
        ["change the tile size"] = (vm, i) => vm.CellSize = 81 + i,
        ["switch pages"] = (vm, i) => vm.SelectedPage = vm.Pages[i + 1],
        ["undo"] = (vm, _) => { vm.Tiles[0].Name += "x"; vm.UndoCommand.Execute(null); }
    };

    [Theory]
    [MemberData(nameof(Actions))]
    public void EditingALargeConfig_StaysWithinTheBudget(string action)
    {
        var vm = Open(out _);
        var best = TimeSpan.MaxValue;
        for (var i = 0; i < 6; i++)
        {
            var started = Stopwatch.GetTimestamp();
            AllActions[action](vm, i);
            // The best run, so that a busy build machine doesn't fail the test.
            best = TimeSpan.FromTicks(Math.Min(best.Ticks, Stopwatch.GetElapsedTime(started).Ticks));
        }

        Assert.True(best < Budget, $"{action} took {best.TotalMilliseconds:0.0} ms");
    }

    [Fact]
    public void ADetachedTileAndItsIcon_AreFreedWhileUndoStillRemembersTheItem()
    {
        var vm = Open(out var icons);
        var (tile, icon) = LoadThenDelete(vm, icons);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(tile.IsAlive, "The deleted tile is still referenced.");
        Assert.False(icon.IsAlive, "The deleted tile's icon is still referenced.");
        vm.UndoCommand.Execute(null);
        Assert.Equal(100, vm.Tiles.Count);
    }

    // Separate, so that no local variable keeps the tile alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Tile, WeakReference Icon) LoadThenDelete(EditorViewModel vm, List<WeakReference> icons)
    {
        var tile = vm.SelectedTile = vm.Tiles[0];
        Assert.NotNull(tile.Icon);
        var icon = icons.Single(i => ReferenceEquals(i.Target, tile.Icon));
        vm.DeleteCommand.Execute(null);
        return (new WeakReference(tile), icon);
    }

    private EditorViewModel Open(out List<WeakReference> icons)
    {
        var config = new LaunchDeckConfig { DefaultPageId = "p0", Pages = new() };
        for (var p = 0; p < 20; p++)
        {
            var page = new LaunchPageConfig { Id = $"p{p}", Name = $"Page {p}" };
            for (var i = 0; i < 100; i++)
            {
                page.Items.Add(new LaunchItemConfig
                {
                    Id = $"{p}-{i}", Name = $"Item {i}", Path = $@"C:\Apps\{p}\{i}.exe",
                    ColumnSpan = 1 + i % 3, RowSpan = 1 + i % 2
                });
            }
            config.Pages.Add(page);
        }
        var path = Path.Combine(_dir, "config.json");
        ConfigLoader.Save(path, config);

        var loaded = icons = new List<WeakReference>();
        return new EditorViewModel(path, null, (_, _) =>
        {
            var icon = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            icon.Freeze();
            loaded.Add(new WeakReference(icon));
            return Task.FromResult<ImageSource?>(icon);
        }, TimeSpan.Zero);
    }
}
