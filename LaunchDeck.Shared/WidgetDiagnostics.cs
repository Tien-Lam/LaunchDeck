using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace LaunchDeck.Shared;

/// <summary>Describes the widget's state for the log, without item names, paths or arguments.</summary>
public static class WidgetDiagnostics
{
    private const int MaxErrors = 5;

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

    /// <summary>
    /// Keeps the position and the broken rule of each error. Text in quotes is a name, ID or path
    /// from the config, so it is left out.
    /// </summary>
    private static string DescribeErrors(string errors)
    {
        var lines = errors.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join("; ", lines.Take(MaxErrors)
            .Select(l => Regex.Replace(l, "\"[^\"]*\"|'[^']*'", "\"...\"")));
        return lines.Length > MaxErrors ? $"{text}; and {lines.Length - MaxErrors} more" : text;
    }
}
