using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace LaunchDeck.Shared;

/// <summary>The config could not be written. The existing config file is unchanged.</summary>
public class ConfigSaveException : Exception
{
    public ConfigSaveException(string path, Exception inner)
        : base($"Could not save \"{path}\": {inner.Message}", inner)
    {
    }
}

public static class ConfigLoader
{
    /// <summary>
    /// Reads, normalizes and validates a config. Never writes: a v1 file stays v1 until <see cref="Save(string, LaunchDeckConfig)"/>.
    /// </summary>
    public static ConfigLoadResult Load(string path)
    {
        if (!File.Exists(path))
            return new ConfigLoadResult { Status = ConfigLoadStatus.FileNotFound };

        try
        {
            var config = ParseJson(File.ReadAllText(path));
            return new ConfigLoadResult { Config = config, Status = ConfigLoadStatus.Success };
        }
        catch (Exception ex) when (ex is JsonException || ex is ConfigValidationException)
        {
            return new ConfigLoadResult { Status = ConfigLoadStatus.ParseError, ErrorMessage = ex.Message };
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // In use by another program, or not allowed. The file itself may be fine.
            return new ConfigLoadResult { Status = ConfigLoadStatus.LoadError, ErrorMessage = ex.Message };
        }
    }

    /// <summary>The previous valid config, kept by each save.</summary>
    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>Where a save keeps an existing file that it could not read, so hand edits are not lost.</summary>
    public static string GetInvalidPath(string path) => path + ".invalid";

    /// <summary>
    /// Normalizes, validates and atomically saves a config, keeping the previous file.
    /// </summary>
    /// <exception cref="ConfigValidationException">The config breaks a rule. Nothing was written.</exception>
    /// <exception cref="ConfigSaveException">Writing failed. The existing config is unchanged.</exception>
    public static void Save(string path, LaunchDeckConfig config) => Save(path, config, ReplaceFile);

    internal static void Save(string path, LaunchDeckConfig config, Action<string, string> replaceFile)
    {
        ConfigNormalizer.Normalize(config);
        var errors = ConfigValidator.Validate(config);
        if (errors.Count > 0)
            throw new ConfigValidationException(errors);

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });

        // Fixed names in the same directory: the final rename stays on one volume, and
        // anything left by a crash is overwritten by the next save.
        var tempPath = path + ".tmp";
        var backupTempPath = path + ".bak.tmp";
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            try
            {
                WriteToDisk(tempPath, json);
                ParseJson(File.ReadAllText(tempPath));

                KeepPreviousFile(path, backupTempPath, replaceFile);
                replaceFile(tempPath, path);
            }
            finally
            {
                TryDelete(tempPath);
                TryDelete(backupTempPath);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is JsonException || ex is ConfigValidationException)
        {
            throw new ConfigSaveException(path, ex);
        }
    }

    private static void WriteToDisk(string path, string text)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush(flushToDisk: true);
    }

    private static void KeepPreviousFile(string path, string backupTempPath, Action<string, string> replaceFile)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            return;

        var previous = Load(path);
        if (previous.Status == ConfigLoadStatus.LoadError)
            throw new IOException(previous.ErrorMessage);

        // An unreadable file must not push out the last good backup.
        var keepPath = previous.Status == ConfigLoadStatus.Success ? GetBackupPath(path) : GetInvalidPath(path);
        File.Copy(path, backupTempPath, overwrite: true);
        // A copied read-only flag would make every later save fail to replace the backup.
        File.SetAttributes(backupTempPath, FileAttributes.Normal);
        replaceFile(backupTempPath, keepPath);
    }

    /// <summary>
    /// Renames over the destination in one step, so a failure leaves the destination as it was.
    /// File.Replace can delete the destination and then fail, and .NET Standard 2.0 has no
    /// overwriting File.Move, so this calls the same Windows API that File.Move uses.
    /// </summary>
    public static void ReplaceFile(string source, string destination)
    {
        const int replaceExisting = 0x1;
        const int writeThrough = 0x8;
        if (!MoveFileEx(source, destination, replaceExisting | writeThrough))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException(error.Message, error);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // The next save overwrites it.
        }
    }

    internal static string StripPackagePath(string localAppData)
    {
        var packagesIdx = localAppData.IndexOf(@"\Packages\", StringComparison.OrdinalIgnoreCase);
        if (packagesIdx >= 0)
            localAppData = localAppData.Substring(0, packagesIdx);
        return localAppData;
    }

    public static string GetDefaultConfigPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        localAppData = StripPackagePath(localAppData);
        return Path.Combine(localAppData, "LaunchDeck", "config.json");
    }

    /// <summary>
    /// Parses v1 or v2 config JSON into a normalized, valid v2 config.
    /// Uses JsonDocument instead of JsonSerializer.Deserialize because UWP's .NET Native AOT
    /// silently ignores [JsonPropertyName] attributes and would produce empty objects. The widget
    /// and the companion both read through this method so they cannot disagree.
    /// Property names match in any casing. Missing or null fields take their defaults; a field of
    /// the wrong type is an error.
    /// </summary>
    /// <exception cref="JsonException">The text is not JSON, or a field has the wrong type.</exception>
    /// <exception cref="ConfigValidationException">The config breaks a rule.</exception>
    public static LaunchDeckConfig ParseJson(string json)
    {
        try
        {
            return ReadConfig(json);
        }
        catch (InvalidOperationException ex)
        {
            // JsonElement throws this for text that is not valid Unicode, such as a lone "\ud800".
            throw new JsonException(ex.Message, ex);
        }
    }

    private static LaunchDeckConfig ReadConfig(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        RequireObject(root, "The config");

        var version = ReadInt(root, "schemaVersion", "", 1);
        if (version < 1 || version > LaunchDeckConfig.CurrentSchemaVersion)
            throw new JsonException(
                $"schemaVersion {version} is not supported. This version of LaunchDeck reads versions 1 to {LaunchDeckConfig.CurrentSchemaVersion}.");

        var config = new LaunchDeckConfig();
        config.FocusLaunchedApps = ReadBool(root, "focusLaunchedApps", "", config.FocusLaunchedApps);
        config.DefaultPageId = ReadString(root, "defaultPageId", "") ?? "";
        if (TryGet(root, "layout", out var layout))
            config.Layout = ReadLayout(layout);

        config.Pages = ReadList(root, "pages", "", ReadPage);
        var v1Items = ReadList(root, "items", "", ReadItem);
        if (v1Items.Count > 0)
        {
            if (config.Pages.Count > 0)
                throw new JsonException("The config has both \"pages\" and top-level \"items\". Move the items into a page.");

            var home = LaunchPageConfig.CreateHome();
            home.Items = v1Items;
            config.Pages.Add(home);
        }

        ConfigNormalizer.Normalize(config);
        var errors = ConfigValidator.Validate(config);
        if (errors.Count > 0)
            throw new ConfigValidationException(errors);
        return config;
    }

    private static LayoutConfig ReadLayout(JsonElement element)
    {
        const string at = "layout";
        RequireObject(element, at);
        var layout = new LayoutConfig();
        layout.MaxColumns = ReadInt(element, "maxColumns", at, layout.MaxColumns);
        layout.CellSize = ReadInt(element, "cellSize", at, layout.CellSize);
        layout.Gap = ReadInt(element, "gap", at, layout.Gap);
        layout.Padding = ReadInt(element, "padding", at, layout.Padding);
        layout.ShowLabels = ReadBool(element, "showLabels", at, layout.ShowLabels);
        return layout;
    }

    private static LaunchPageConfig ReadPage(JsonElement element, string at) => new()
    {
        Id = ReadString(element, "id", at) ?? "",
        Name = ReadString(element, "name", at) ?? "",
        Items = ReadList(element, "items", at, ReadItem)
    };

    private static LaunchItemConfig ReadItem(JsonElement element, string at)
    {
        var item = new LaunchItemConfig
        {
            Id = ReadString(element, "id", at) ?? "",
            Name = ReadString(element, "name", at) ?? "",
            Path = ReadString(element, "path", at) ?? "",
            Args = ReadString(element, "args", at),
            Icon = ReadString(element, "icon", at)
        };
        item.ColumnSpan = ReadInt(element, "columnSpan", at, item.ColumnSpan);
        item.RowSpan = ReadInt(element, "rowSpan", at, item.RowSpan);

        if (TryGet(element, "type", out var type))
            item.Type = ReadType(type, at);
        return item;
    }

    private static LaunchItemType ReadType(JsonElement value, string at)
    {
        // Numbers were accepted by the v1 desktop reader. Enum.TryParse handles both forms.
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        if (Enum.TryParse<LaunchItemType>(text, true, out var type) &&
            type >= LaunchItemType.Exe && type <= LaunchItemType.Store)
            return type;
        throw new JsonException($"{Label(at, "type")} must be \"exe\", \"url\" or \"store\".");
    }

    private static List<T> ReadList<T>(JsonElement parent, string name, string at, Func<JsonElement, string, T> read)
    {
        var list = new List<T>();
        if (!TryGet(parent, name, out var value))
            return list;
        if (value.ValueKind != JsonValueKind.Array)
            throw new JsonException($"{Label(at, name)} must be an array.");

        foreach (var element in value.EnumerateArray())
        {
            var elementAt = $"{Label(at, name)}[{list.Count}]";
            RequireObject(element, elementAt);
            list.Add(read(element, elementAt));
        }
        return list;
    }

    private static string? ReadString(JsonElement parent, string name, string at)
    {
        if (!TryGet(parent, name, out var value))
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new JsonException($"{Label(at, name)} must be a string.");
        return value.GetString();
    }

    private static int ReadInt(JsonElement parent, string name, string at, int fallback)
    {
        if (!TryGet(parent, name, out var value))
            return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new JsonException($"{Label(at, name)} must be a whole number.");
        return number;
    }

    private static bool ReadBool(JsonElement parent, string name, string at, bool fallback)
    {
        if (!TryGet(parent, name, out var value))
            return fallback;
        if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
            throw new JsonException($"{Label(at, name)} must be true or false.");
        return value.GetBoolean();
    }

    /// <summary>Finds a non-null property in any casing. The last match wins, as in JsonSerializer.</summary>
    private static bool TryGet(JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        foreach (var property in parent.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                value = property.Value;
        }
        return value.ValueKind != JsonValueKind.Undefined && value.ValueKind != JsonValueKind.Null;
    }

    private static void RequireObject(JsonElement element, string label)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException($"{label} must be a JSON object.");
    }

    private static string Label(string at, string name) => at.Length == 0 ? name : $"{at}.{name}";
}
