using System.Globalization;

namespace MinimalLauncher;

// Stack entry for a hosted widget: "native:<appWidgetId>|<package>/<class>".
// Legacy entries may have no (or a malformed) component part; the id alone is still valid.
internal readonly record struct NativeWidgetEntry(int AppWidgetId, string? Package, string? Class)
{
    public const string Prefix = "native:";

    public string Format() =>
        Package is not null && Class is not null
            ? $"{Prefix}{AppWidgetId}|{Package}/{Class}"
            : $"{Prefix}{AppWidgetId}";

    public static bool TryParse(string? entry, out NativeWidgetEntry result)
    {
        result = default;
        if (entry is null || !entry.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        var parts = entry[Prefix.Length..].Split('|', 2);
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return false;

        string? package = null, cls = null;
        if (parts.Length == 2)
        {
            var slash = parts[1].IndexOf('/');
            if (slash > 0 && slash < parts[1].Length - 1)
            {
                package = parts[1][..slash];
                cls = parts[1][(slash + 1)..];
            }
        }

        result = new NativeWidgetEntry(id, package, cls);
        return true;
    }

    // Keeps built-ins and every parseable hosted entry (first one wins per id).
    // Dropped entries are unparseable or duplicates; their ids must NOT be released,
    // because a duplicate id belongs to an entry we kept.
    public static (List<string> Kept, List<string> Dropped) Restore(IEnumerable<string> saved)
    {
        var kept = new List<string>();
        var dropped = new List<string>();
        var ids = new HashSet<int>();

        foreach (var entry in saved)
        {
            if (entry.StartsWith("builtin:", StringComparison.Ordinal))
                kept.Add(entry);
            else if (TryParse(entry, out var native) && ids.Add(native.AppWidgetId))
                kept.Add(entry);
            else
                dropped.Add(entry);
        }

        return (kept, dropped);
    }
}