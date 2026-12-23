using System;
using System.Collections.Generic;
using System.Linq;

namespace LaunchDeck.Shared;

/// <summary>
/// Repairs what can be repaired without guessing: missing pages, missing IDs and an unresolved
/// default page. The same input always gives the same result, and normalizing twice changes
/// nothing. Anything ambiguous, such as a duplicate ID, is left for <see cref="ConfigValidator"/>.
/// </summary>
public static class ConfigNormalizer
{
    public static void Normalize(LaunchDeckConfig config)
    {
        config.SchemaVersion = LaunchDeckConfig.CurrentSchemaVersion;

        if (config.Pages.Count == 0)
            config.Pages.Add(LaunchPageConfig.CreateHome());

        FillMissingIds(config.Pages, p => p.Id, (p, id) => p.Id = id, "page-");
        FillMissingIds(config.Pages.SelectMany(p => p.Items).ToList(), i => i.Id, (i, id) => i.Id = id, "item-");

        if (!config.Pages.Exists(p => p.Id == config.DefaultPageId))
            config.DefaultPageId = config.Pages[0].Id;
    }

    private static void FillMissingIds<T>(List<T> entries, Func<T, string> getId, Action<T, string> setId, string prefix)
    {
        var used = new HashSet<string>(entries.Select(getId), StringComparer.Ordinal);
        var next = 1;
        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(getId(entry)))
                continue;

            while (!used.Add(prefix + next))
                next++;
            setId(entry, prefix + next);
        }
    }
}
