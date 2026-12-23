using System.Text.Json;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public sealed class EditorHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-history-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Edits => new(AllEdits.Keys);

    private static readonly Dictionary<string, Action<EditorModel>> AllEdits = new()
    {
        ["add"] = m => m.Add(LaunchItemType.Url, "Site", "https://example.com"),
        ["delete"] = m => m.Remove("b"),
        ["edit"] = m => m.Update("a", i => { i.Path = "new.exe"; i.Args = "-x"; i.Icon = "i.png"; }),
        ["rename"] = m => m.Rename("a", "Renamed"),
        ["reorder"] = m => m.MoveTo("a", 3),
        ["resize"] = m => m.Resize("a", 2, 2),
        ["setting"] = m => m.FocusLaunchedApps = false,
        ["move to page"] = m => m.MoveToPage("a", "games"),
        ["add page"] = m => m.AddPage("New"),
        ["duplicate page"] = m => m.DuplicatePage("home", "Copy"),
        ["rename page"] = m => m.RenamePage("home", "Renamed"),
        ["move page"] = m => m.MovePage("home", 1),
        ["default page"] = m => m.SetDefaultPage("games"),
        ["delete page"] = m => m.RemovePage("home"),
        ["columns"] = m => m.SetMaxColumns(2),
        ["cell size"] = m => m.SetCellSize(100),
        ["gap"] = m => m.SetGap(0),
        ["labels"] = m => m.SetShowLabels(false)
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public void EveryEdit_CanBeUndoneAndRedone(string edit)
    {
        var model = Load();
        var before = Save(model);
        model.SelectItem("a");

        AllEdits[edit](model);
        var after = Save(model);
        Assert.NotEqual(before, after);

        Assert.True(model.Undo());
        Assert.Equal(before, Save(model));
        Assert.Equal("a", model.SelectedItemId);
        Assert.False(model.CanUndo);

        Assert.True(model.Redo());
        Assert.Equal(after, Save(model));
        Assert.False(model.CanRedo);
    }

    [Fact]
    public void ALongMixOfEdits_UndoesStepByStep()
    {
        var model = Load();
        var states = new List<string> { Save(model) };
        foreach (var edit in AllEdits.Values)
        {
            edit(model);
            states.Add(Save(model));
        }

        foreach (var expected in states.AsEnumerable().Reverse().Skip(1))
        {
            model.Undo();
            Assert.Equal(expected, Save(model));
        }
        foreach (var expected in states.Skip(1))
        {
            model.Redo();
            Assert.Equal(expected, Save(model));
        }
    }

    [Fact]
    public void UndoAndRedo_ShowThePageAndItemThatChanged()
    {
        var model = Load();
        model.SelectItem("b");
        model.Remove("b");
        Assert.Equal("c", model.SelectedItemId);
        model.SelectPage("games");

        model.Undo();
        Assert.Equal(("home", "b"), (model.CurrentPage.Id, model.SelectedItemId));

        model.SelectPage("games");
        model.Redo();
        Assert.Equal(("home", "c"), (model.CurrentPage.Id, model.SelectedItemId));
    }

    [Fact]
    public void OnlyANewChange_ClearsRedo()
    {
        var model = Load();
        model.Rename("a", "One");
        model.Undo();

        model.SelectItem("b");
        model.SelectPage("games");
        model.SelectPage("home");
        // None of these change anything.
        model.Rename("a", "A");
        model.Rename("a", "  ");
        model.MoveTo("a", 0);
        model.Resize("a", 1, 1);
        model.Resize("a", 9, 1);
        Assert.True(model.CanRedo);
        Assert.False(model.IsDirty);

        model.Rename("a", "Two");
        Assert.False(model.CanRedo);
    }

    [Fact]
    public void TypingInOneField_IsOneStep()
    {
        var model = Load();
        Type(model, "a", "Name", "N", "Ne", "New");
        Type(model, "a", "Path", "p", "pa");

        model.Undo();
        Assert.Equal(("New", "a.exe"), (model.Items[0].Name, model.Items[0].Path));

        model.Undo();
        Assert.Equal("A", model.Items[0].Name);
        Assert.False(model.CanUndo);
    }

    [Fact]
    public void ReturningToAField_StartsANewStep()
    {
        var model = Load();
        Type(model, "a", "Name", "One");
        model.SelectItem("b");
        model.SelectItem("a");
        Type(model, "a", "Name", "Two");

        model.Undo();

        Assert.Equal("One", model.Items[0].Name);
    }

    [Fact]
    public void Save_IsTheCleanPoint_EvenInTheMiddleOfTyping()
    {
        var model = Load();
        Type(model, "a", "Name", "Saved");
        Save(model);
        Assert.False(model.IsDirty);

        Type(model, "a", "Name", "Later");
        Assert.True(model.IsDirty);

        model.Undo();
        Assert.Equal("Saved", model.Items[0].Name);
        Assert.False(model.IsDirty);

        model.Undo();
        Assert.True(model.IsDirty);
        model.Redo();
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void ADifferentChangeAfterUndoingPastTheSave_StaysDirty()
    {
        var model = Load();
        model.Rename("a", "Saved");
        Save(model);
        model.Undo();

        model.Rename("a", "Other");

        Assert.True(model.IsDirty);
    }

    [Fact]
    public void History_KeepsOnlyTheLatestSteps()
    {
        var model = Load();
        for (var i = 0; i < EditorHistory.Limit + 5; i++)
            model.Rename("a", $"Name {i}");

        var undone = 0;
        while (model.Undo()) undone++;

        Assert.Equal(EditorHistory.Limit, undone);
        Assert.Equal("Name 4", model.Items[0].Name);
    }

    [Fact]
    public void Copy_HasEveryFieldAndSharesNoObject()
    {
        // Every value differs from its default, so a field that isn't copied shows up.
        var config = new LaunchDeckConfig
        {
            SchemaVersion = 7,
            FocusLaunchedApps = false,
            DefaultPageId = "p",
            Layout = new LayoutConfig { MaxColumns = 6, CellSize = 90, Gap = 3, Padding = 5, ShowLabels = false },
            Pages =
            [
                new LaunchPageConfig
                {
                    Id = "p", Name = "P",
                    Items =
                    [
                        new LaunchItemConfig
                        {
                            Id = "i", Name = "I", Type = LaunchItemType.Store, Path = "x", Args = "y", Icon = "z",
                            ColumnSpan = 2, RowSpan = 3
                        }
                    ]
                }
            ]
        };

        var copy = EditorHistory.Copy(config);

        Assert.Equal(JsonSerializer.Serialize(config), JsonSerializer.Serialize(copy));
        Assert.NotSame(config.Layout, copy.Layout);
        Assert.NotSame(config.Pages[0].Items[0], copy.Pages[0].Items[0]);
    }

    private EditorModel Load()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """
            {"schemaVersion":2,"defaultPageId":"home","pages":[
              {"id":"home","name":"Home","items":[
                {"id":"a","name":"A","path":"a.exe"},
                {"id":"b","name":"B","path":"b.exe","columnSpan":2},
                {"id":"c","name":"C","path":"c.exe"}]},
              {"id":"games","name":"Games","items":[]}]}
            """);
        var model = new EditorModel();
        model.Load(path);
        return model;
    }

    /// <summary>Saves and returns the file, which is the whole state the user would keep.</summary>
    private string Save(EditorModel model)
    {
        var path = Path.Combine(_dir, "saved.json");
        model.Save(path);
        return File.ReadAllText(path);
    }

    private static void Type(EditorModel model, string itemId, string field, params string[] values)
    {
        foreach (var value in values)
            model.Update(itemId, i => typeof(LaunchItemConfig).GetProperty(field)!.SetValue(i, value), field);
    }
}
