using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public sealed class EditorViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-vm-").FullName;
    private readonly FakeIcons _icons = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Tiles_SitExactlyWhereTheSharedEnginePutsThem()
    {
        var vm = Open();

        var expected = GridLayout.Arrange(
            ConfigLoader.ParseJson(File.ReadAllText(ConfigPath)).Pages[0].Items, new LayoutConfig(), 400);

        Assert.Equal(expected.Placements.Select(p => (p.ItemId, p.X, p.Y, p.Width, p.Height)),
            vm.Tiles.Select(t => (t.Id, t.X, t.Y, t.Width, t.Height)));
        Assert.Equal(expected.ContentHeight, vm.PreviewHeight);
    }

    // Prevents: a problem that names a field by another name than the panel does.
    [Fact]
    public void AnEmptyPath_IsNamedAfterWhatTheItemOpens()
    {
        var vm = Open();
        vm.AddExeCommand.Execute(null);
        Assert.Equal(("Program file", "“Program file” is empty."), (vm.SelectedTile!.PathLabel, vm.SelectedTile.Issues));
        vm.AddUrlCommand.Execute(null);
        Assert.Equal(("Web address", "“Web address” is empty."), (vm.SelectedTile!.PathLabel, vm.SelectedTile.Issues));
        vm.AddStoreCommand.Execute(null);
        Assert.Equal(("Store app", "“Store app” is empty."), (vm.SelectedTile!.PathLabel, vm.SelectedTile.Issues));
    }

    [Fact]
    public void Moving_KeepsTheSameTileSelected()
    {
        var vm = Open();
        var tile = vm.SelectedTile = vm.Tiles[0];

        vm.MoveLaterCommand.Execute(null);

        Assert.Equal(["b", "a"], vm.Tiles.Select(t => t.Id));
        Assert.Same(tile, vm.SelectedTile);
        Assert.Same(tile, vm.Tiles[1]);
    }

    [Fact]
    public void Editing_ATileThatIsNoLongerSelected_ChangesOnlyThatItem()
    {
        var vm = Open();
        var first = vm.Tiles[0];
        vm.SelectedTile = first;
        vm.SelectedTile = vm.Tiles[1];

        first.Name = "Renamed";

        Assert.Equal("Renamed", vm.Tiles[0].Name);
        Assert.Equal("B", vm.Tiles[1].Name);
    }

    [Fact]
    public void Editing_ATileFromAnotherPage_ChangesNothingOnThisOne()
    {
        var vm = Open();
        var first = vm.Tiles[0];
        vm.SelectedPage = vm.Pages[1];

        first.Name = "Late edit";

        Assert.Equal("D", Assert.Single(vm.Tiles).Name);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void ANullSelectionFromThePageList_KeepsTheCurrentPage()
    {
        var vm = Open();
        vm.SelectedPage = vm.Pages[1];

        vm.SelectedPage = null!;

        Assert.Equal("games", vm.SelectedPage!.Id);
    }

    [Fact]
    public void PreviewChanges_AreNotWrittenUntilSave()
    {
        var before = Write();
        var vm = Open();

        vm.AddUrlCommand.Execute(null);
        vm.SelectedTile!.Path = "https://example.com";
        vm.SelectedTile = vm.Tiles[0];
        vm.DeleteCommand.Execute(null);

        Assert.Equal(before, File.ReadAllText(ConfigPath));
        Assert.True(vm.IsDirty);
        Assert.True(vm.TrySave());
        Assert.NotEqual(before, File.ReadAllText(ConfigPath));
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void AnIconThatArrivesAfterThePathChanged_IsIgnored()
    {
        var vm = Open();
        var tile = vm.Tiles[0];
        tile.Path = "new.exe";
        var wanted = NewImage();

        _icons.Finish("new.exe", wanted);
        _icons.Finish("a.exe", NewImage());

        Assert.Same(wanted, tile.Icon);
    }

    [Fact]
    public void SwitchingPages_LoadsOnlyThatPageAndDropsPendingIcons()
    {
        var vm = Open();
        var first = vm.Tiles[0];
        Assert.DoesNotContain("d.exe", _icons.Requested);

        vm.SelectedPage = vm.Pages[1];
        _icons.Finish("a.exe", NewImage());

        Assert.Contains("d.exe", _icons.Requested);
        Assert.Null(first.Icon);
        Assert.True(_icons.WasCancelled("a.exe"));
    }

    [Fact]
    public void EditingOnlyTheName_DoesNotReloadTheIcon()
    {
        var vm = Open();

        vm.Tiles[0].Name = "Renamed";
        vm.SelectedTile = vm.Tiles[0];
        vm.MoveLaterCommand.Execute(null);

        Assert.Single(_icons.Requested, "a.exe");
    }

    [Fact]
    public void ALargePage_LoadsAFewIconsAtATime()
    {
        var items = string.Join(",", Enumerable.Range(0, 20).Select(i => $$"""{"id":"{{i}}","name":"N","path":"{{i}}.exe"}"""));
        File.WriteAllText(ConfigPath, $$"""{"items":[{{items}}]}""");
        var vm = Create();
        Assert.Equal(4, _icons.Requested.Count);

        _icons.Finish("0.exe", NewImage());

        // The next load starts on another thread.
        Assert.True(SpinWait.SpinUntil(() => _icons.Requested.Count == 5, TimeSpan.FromSeconds(10)));
        Assert.NotNull(vm.Tiles[0].Icon);
    }

    [Theory]
    [InlineData("exe", false)]
    [InlineData("url", true)]
    public void StalledIcons_DoNotHoldUpOthers(string stalledType, bool samePage)
    {
        // Enough loads that never finish to fill every slot, then a local icon.
        var stalled = string.Join(",", Enumerable.Range(0, 4).Select(i =>
            $$"""{"id":"{{i}}","name":"N","type":"{{stalledType}}","path":"https://{{i}}.test"}"""));
        const string local = """{"id":"local","name":"L","path":"local.exe"}""";
        File.WriteAllText(ConfigPath, samePage
            ? $$"""{"items":[{{stalled}},{{local}}]}"""
            : $$"""{"schemaVersion":2,"pages":[{"id":"1","name":"1","items":[{{stalled}}]},{"id":"2","name":"2","items":[{{local}}]}]}""");
        var vm = Create();

        if (!samePage)
            vm.SelectedPage = vm.Pages[1];

        Assert.True(SpinWait.SpinUntil(() => _icons.Requested.Contains("local.exe"), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ItemsThatShareAnExe_AllGetItsIcon()
    {
        // Several rounds, because lookups that collide only do so some of the time.
        for (var round = 0; round < 10; round++)
        {
            // A new path each round, so the icon is never already cached.
            var exe = Path.Combine(_dir, $"{Guid.NewGuid():N}.exe");
            File.Copy(@"C:\Windows\notepad.exe", exe);
            var request = new IconRequest(LaunchItemType.Exe, exe, null);

            var icons = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => IconSource.LoadAsync(request, default)));

            Assert.All(icons, Assert.NotNull);
        }
    }

    [Fact]
    public void Decode_ScalesDownLargeImagesAndRejectsDamagedOnes()
    {
        var wide = new WriteableBitmap(1024, 512, 96, 96, PixelFormats.Bgr32, null);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(wide));
        using var png = new MemoryStream();
        encoder.Save(png);

        var decoded = Assert.IsAssignableFrom<BitmapSource>(IconSource.Decode(png.ToArray()));

        Assert.Equal((256, 128), (decoded.PixelWidth, decoded.PixelHeight));
        Assert.True(decoded.IsFrozen);
        Assert.Null(IconSource.Decode([1, 2, 3]));
    }

    private string ConfigPath => Path.Combine(_dir, "config.json");

    private string Write()
    {
        const string json = """
            {"schemaVersion":2,"defaultPageId":"home","pages":[
              {"id":"home","name":"Home","items":[
                {"id":"a","name":"A","path":"a.exe","columnSpan":2,"rowSpan":2},
                {"id":"b","name":"B","path":"b.exe"}]},
              {"id":"games","name":"Games","items":[{"id":"d","name":"D","path":"d.exe"}]}]}
            """;
        File.WriteAllText(ConfigPath, json);
        return json;
    }

    private EditorViewModel Open()
    {
        Write();
        return Create();
    }

    private EditorViewModel Create() => new(ConfigPath, null, _icons.Load, TimeSpan.Zero);

    private static ImageSource NewImage()
    {
        var image = new DrawingImage();
        image.Freeze();
        return image;
    }

    /// <summary>Icons that load only when the test says so, on the test's own thread.</summary>
    private sealed class FakeIcons
    {
        private readonly ConcurrentDictionary<string, (TaskCompletionSource<ImageSource?> Result, CancellationToken Cancellation)> _pending = new();

        public ConcurrentQueue<string> Requested { get; } = new();

        public Task<ImageSource?> Load(IconRequest request, CancellationToken cancellation)
        {
            var result = new TaskCompletionSource<ImageSource?>();
            _pending[request.Path] = (result, cancellation);
            Requested.Enqueue(request.Path);
            return result.Task;
        }

        public void Finish(string path, ImageSource image) => _pending[path].Result.SetResult(image);

        public bool WasCancelled(string path) => _pending[path].Cancellation.IsCancellationRequested;
    }
}
