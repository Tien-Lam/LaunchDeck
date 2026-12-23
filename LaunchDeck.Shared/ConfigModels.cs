using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LaunchDeck.Shared;

/// <summary>
/// The versioned LaunchDeck configuration. Valid ranges are in <see cref="ConfigLimits"/>.
/// </summary>
public class LaunchDeckConfig
{
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("focusLaunchedApps")]
    public bool FocusLaunchedApps { get; set; } = true;

    /// <summary>ID of the page shown first. Always resolves after normalization.</summary>
    [JsonPropertyName("defaultPageId")]
    public string DefaultPageId { get; set; } = LaunchPageConfig.HomeId;

    [JsonPropertyName("layout")]
    public LayoutConfig Layout { get; set; } = new();

    /// <summary>Pages in display order. Never empty after normalization.</summary>
    [JsonPropertyName("pages")]
    public List<LaunchPageConfig> Pages { get; set; } = new() { LaunchPageConfig.CreateHome() };

    /// <summary>The page named by <see cref="DefaultPageId"/>, or the first page.</summary>
    [JsonIgnore]
    public LaunchPageConfig DefaultPage => Pages.Find(p => p.Id == DefaultPageId) ?? Pages[0];
}

/// <summary>
/// Grid settings shared by every page. Sizes are device-independent pixels.
/// The defaults reproduce the original grid: four columns of 80px tiles on an 88px pitch.
/// </summary>
public class LayoutConfig
{
    /// <summary>Most columns to use; narrow windows may show fewer.</summary>
    [JsonPropertyName("maxColumns")]
    public int MaxColumns { get; set; } = 4;

    /// <summary>Width and height of a 1x1 tile, excluding the gap.</summary>
    [JsonPropertyName("cellSize")]
    public int CellSize { get; set; } = 80;

    /// <summary>Space between adjacent tiles.</summary>
    [JsonPropertyName("gap")]
    public int Gap { get; set; } = 8;

    /// <summary>Space between the grid and each edge of the window.</summary>
    [JsonPropertyName("padding")]
    public int Padding { get; set; } = 8;

    [JsonPropertyName("showLabels")]
    public bool ShowLabels { get; set; } = true;
}

public class LaunchPageConfig
{
    public const string HomeId = "home";
    public const string HomeName = "Home";

    /// <summary>Stable ID, unique among pages.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>Display name. Must not be blank; two pages may share a name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>Items in placement order. Coordinates are never stored.</summary>
    [JsonPropertyName("items")]
    public List<LaunchItemConfig> Items { get; set; } = new();

    public static LaunchPageConfig CreateHome() => new() { Id = HomeId, Name = HomeName };
}

public class LaunchItemConfig
{
    /// <summary>
    /// Stable ID, unique across the whole config so an item keeps it when moved between pages.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LaunchItemType Type { get; set; }

    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("args")]
    public string? Args { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    /// <summary>Grid columns covered, from 1 to the layout's maxColumns. Narrowed to fit when fewer columns are shown.</summary>
    [JsonPropertyName("columnSpan")]
    public int ColumnSpan { get; set; } = 1;

    /// <summary>Grid rows covered.</summary>
    [JsonPropertyName("rowSpan")]
    public int RowSpan { get; set; } = 1;

    /// <summary>Creates an ID for an item added by the user.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");
}

/// <summary>
/// Inclusive valid ranges. At the largest cell size, gap and padding, two columns
/// still fit the widget's 300px minimum width (2 * 120 + 24 + 2 * 16 = 296).
/// </summary>
public static class ConfigLimits
{
    public const int MinColumns = 2;
    public const int MaxColumns = 8;
    public const int MinCellSize = 48;
    public const int MaxCellSize = 120;
    public const int MinGap = 0;
    public const int MaxGap = 24;
    public const int MinPadding = 0;
    public const int MaxPadding = 16;

    /// <summary>Lowest row or column span. Column spans are capped by the config's maxColumns.</summary>
    public const int MinSpan = 1;
    public const int MaxRowSpan = 4;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LaunchItemType
{
    Exe,
    Url,
    Store
}

public class ConfigLoadResult
{
    public LaunchDeckConfig? Config { get; set; }
    public ConfigLoadStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
}

public enum ConfigLoadStatus
{
    Success,
    FileNotFound,
    ParseError,
    LoadError
}
