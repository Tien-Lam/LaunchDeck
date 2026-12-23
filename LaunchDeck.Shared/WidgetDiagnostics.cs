using System.Linq;
using System.Text.RegularExpressions;

namespace LaunchDeck.Shared;

/// <summary>Describes the widget's state for the log, without item names, paths or arguments.</summary>
public static class WidgetDiagnostics
{
    private const int MaxErrors = 5;

    // Copies nothing but these words and numbers. Error messages also quote names and paths, which
    // can contain any text, so removing just those would not be reliable.
    private static readonly Regex LayoutError = new(
        @"(?:pages\[\d+\]\.)?(?:items\[\d+\]\.)?" +
        @"\b(?:layout|(?:layout\.)?(?:maxColumns|cellSize|gap|padding|showLabels)|columnSpan|rowSpan)" +
        @" must be (?:from \d+ to \d+, but is -?\d+|a whole number|true or false|a JSON object)");

    public static string Describe(WidgetState state)
    {
        // A load error can quote a file path in any form, so only its status is logged here.
        if (state.Status == WidgetStatus.InvalidConfig)
            return $"status={state.Status} rejected: {DescribeErrors(state.Error ?? "")}";
        if (state.Config == null)
            return $"status={state.Status}";

        var text = $"status={state.Status} schema={state.Config.SchemaVersion} pages={state.Config.Pages.Count}" +
            $" page={state.CurrentPage!.Id} items={state.CurrentPage.Items.Count}";
        if (state.Layout == null)
            return text;

        var narrowed = state.Layout.Placements.Where((p, i) => p.ColumnSpan < state.CurrentPage.Items[i].ColumnSpan).Count();
        return $"{text} columns={state.Layout.Grid.Columns} rows={state.Layout.Rows} narrowed={narrowed}";
    }

    /// <summary>Lists the layout settings and spans that broke a rule. Other errors are not described.</summary>
    private static string DescribeErrors(string errors)
    {
        var found = LayoutError.Matches(errors).Cast<Match>().Select(m => m.Value).ToList();
        if (found.Count == 0)
            return "no layout errors, see the message in the widget";

        var text = string.Join("; ", found.Take(MaxErrors));
        return found.Count > MaxErrors ? $"{text}; and {found.Count - MaxErrors} more" : text;
    }
}
