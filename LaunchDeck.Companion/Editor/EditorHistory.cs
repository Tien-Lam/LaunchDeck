using System.Collections.Generic;
using System.Linq;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>What the user was looking at. Restored with the config, so undo shows what it changed.</summary>
internal readonly record struct EditorView(string PageId, string? ItemId);

/// <summary>One undoable change: the config on its other side, and what was on screen on each side.</summary>
internal sealed record HistoryStep(LaunchDeckConfig Config, int Revision, EditorView Before, EditorView After);

/// <summary>
/// Undo and redo as copies of the config. A copy holds only settings and item fields, never icons,
/// and shares its text with the original. Only the last <see cref="Limit"/> changes are kept.
/// </summary>
internal sealed class EditorHistory
{
    public const int Limit = 100;

    // The newest step is last.
    private readonly List<HistoryStep> _undo = new();
    private readonly List<HistoryStep> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>Records a new change. What was undone before it can no longer be redone.</summary>
    public void Add(HistoryStep step)
    {
        _redo.Clear();
        _undo.Add(step);
        if (_undo.Count > Limit)
            _undo.RemoveAt(0);
    }

    /// <summary>Makes the latest change cover a further edit that belongs to it.</summary>
    public void ExtendLast(EditorView after) => _undo[^1] = _undo[^1] with { After = after };

    /// <summary>Takes the latest change off the undo list and stores the current config for redoing it.</summary>
    public HistoryStep Undo(LaunchDeckConfig current, int revision) => Swap(_undo, _redo, current, revision);

    public HistoryStep Redo(LaunchDeckConfig current, int revision) => Swap(_redo, _undo, current, revision);

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    public static LaunchDeckConfig Copy(LaunchDeckConfig config) => new()
    {
        SchemaVersion = config.SchemaVersion,
        FocusLaunchedApps = config.FocusLaunchedApps,
        DefaultPageId = config.DefaultPageId,
        Layout = new LayoutConfig
        {
            MaxColumns = config.Layout.MaxColumns,
            CellSize = config.Layout.CellSize,
            Gap = config.Layout.Gap,
            Padding = config.Layout.Padding,
            ShowLabels = config.Layout.ShowLabels
        },
        Pages = config.Pages.Select(page => new LaunchPageConfig
        {
            Id = page.Id,
            Name = page.Name,
            Items = page.Items.Select(Copy).ToList()
        }).ToList()
    };

    public static LaunchItemConfig Copy(LaunchItemConfig item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Type = item.Type,
        Path = item.Path,
        Args = item.Args,
        Icon = item.Icon,
        ColumnSpan = item.ColumnSpan,
        RowSpan = item.RowSpan
    };

    private static HistoryStep Swap(List<HistoryStep> from, List<HistoryStep> to, LaunchDeckConfig current, int revision)
    {
        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(step with { Config = current, Revision = revision });
        return step;
    }
}
