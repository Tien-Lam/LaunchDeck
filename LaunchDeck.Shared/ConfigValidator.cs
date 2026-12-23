using System;
using System.Collections.Generic;

namespace LaunchDeck.Shared;

public class ConfigValidationException : Exception
{
    public ConfigValidationException(IReadOnlyList<string> errors) : base(string.Join("\n", errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>
/// Checks the rules a normalized config must meet before it can be displayed or saved.
/// Each error names the page or item and the rule it breaks.
/// </summary>
public static class ConfigValidator
{
    public static List<string> Validate(LaunchDeckConfig config)
    {
        var errors = new List<string>();

        var layout = config.Layout;
        CheckLayout(errors, layout);

        if (config.Pages.Count == 0)
            errors.Add("The config must have at least one page.");
        else if (!config.Pages.Exists(p => p.Id == config.DefaultPageId))
            errors.Add($"defaultPageId \"{config.DefaultPageId}\" does not match any page.");

        var pageIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var itemIds = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var p = 0; p < config.Pages.Count; p++)
        {
            var page = config.Pages[p];
            var pageLabel = Describe("Page", p, page.Name);
            CheckId(errors, pageIds, pageLabel, page.Id);
            if (string.IsNullOrWhiteSpace(page.Name))
                errors.Add($"{pageLabel}: name must not be empty.");

            for (var i = 0; i < page.Items.Count; i++)
            {
                var item = page.Items[i];
                var itemLabel = $"{pageLabel}, {Describe("item", i, item.Name)}";
                CheckId(errors, itemIds, itemLabel, item.Id);
                CheckSpans(errors, itemLabel, item, layout);
            }
        }

        return errors;
    }

    internal static void CheckLayout(List<string> errors, LayoutConfig layout)
    {
        CheckRange(errors, "layout.maxColumns", layout.MaxColumns, ConfigLimits.MinColumns, ConfigLimits.MaxColumns);
        CheckRange(errors, "layout.cellSize", layout.CellSize, ConfigLimits.MinCellSize, ConfigLimits.MaxCellSize);
        CheckRange(errors, "layout.gap", layout.Gap, ConfigLimits.MinGap, ConfigLimits.MaxGap);
        CheckRange(errors, "layout.padding", layout.Padding, ConfigLimits.MinPadding, ConfigLimits.MaxPadding);
    }

    internal static void CheckSpans(List<string> errors, string label, LaunchItemConfig item, LayoutConfig layout)
    {
        CheckRange(errors, $"{label}: columnSpan", item.ColumnSpan, ConfigLimits.MinSpan, GetMaxColumnSpan(layout));
        CheckRange(errors, $"{label}: rowSpan", item.RowSpan, ConfigLimits.MinSpan, ConfigLimits.MaxRowSpan);
    }

    internal static bool IsSupportedSpan(LayoutConfig layout, int columnSpan, int rowSpan) =>
        columnSpan >= ConfigLimits.MinSpan && columnSpan <= GetMaxColumnSpan(layout) &&
        rowSpan >= ConfigLimits.MinSpan && rowSpan <= ConfigLimits.MaxRowSpan;

    // An out-of-range maxColumns is reported on its own; don't blame every wide tile for it too.
    private static int GetMaxColumnSpan(LayoutConfig layout) =>
        Math.Min(Math.Max(layout.MaxColumns, ConfigLimits.MinColumns), ConfigLimits.MaxColumns);

    internal static string Describe(string kind, int index, string name) =>
        string.IsNullOrWhiteSpace(name) ? $"{kind} {index + 1}" : $"{kind} {index + 1} (\"{name}\")";

    private static void CheckRange(List<string> errors, string label, int value, int min, int max)
    {
        if (value < min || value > max)
            errors.Add($"{label} must be from {min} to {max}, but is {value}.");
    }

    private static void CheckId(List<string> errors, Dictionary<string, string> owners, string label, string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            errors.Add($"{label}: id must not be empty.");
        else if (owners.TryGetValue(id, out var owner))
            errors.Add($"{label}: id \"{id}\" is already used by {owner}. Remove it to have a new one generated.");
        else
            owners.Add(id, label);
    }
}
