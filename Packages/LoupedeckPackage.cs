using System.Text.RegularExpressions;

namespace LoupixDeck.Plugin.LPlugBridge.Packages;

/// <summary>How a Loupedeck plugin is started.</summary>
public enum PackageRuntime
{
    Unknown,
    DotNet,
    NodeJs
}

/// <summary>The flat fields of a <c>LoupedeckPackage.yaml</c> that decide how a plugin starts.</summary>
public sealed class PackageInfo
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Version { get; init; } = "";
    public PackageRuntime Runtime { get; init; }

    /// <summary>The file that starts the plugin, relative to the package root, with '/' separators.</summary>
    public string Entry { get; init; } = "";
}

/// <summary>
/// Reads a <c>.lplug4</c> package's metadata. Only top-level <c>key: value</c> pairs are read;
/// the fields that decide how a plugin starts are all flat.
/// </summary>
public static partial class LoupedeckPackage
{
    public const string MetadataPath = "metadata/LoupedeckPackage.yaml";
    public const string MetadataAtRoot = "LoupedeckPackage.yaml";

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>A name that is safe as a folder name and in a command parameter.</summary>
    public static bool ValidName(string? name) => !string.IsNullOrEmpty(name) && NamePattern().IsMatch(name);

    /// <summary>Top-level <c>key: value</c> pairs. Indented lines, list items, comments and blanks are skipped.</summary>
    public static Dictionary<string, string> Parse(string? text)
    {
        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] is ' ' or '\t' or '#' or '-')
                continue;

            int split = line.IndexOf(':');
            if (split <= 0)
                continue;

            string value = line[(split + 1)..].Trim();
            int comment = value.IndexOf(" #", StringComparison.Ordinal);
            if (comment >= 0)
                value = value[..comment].TrimEnd();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
                value = value[1..^1];

            fields[line[..split].Trim()] = value;
        }

        return fields;
    }

    public static PackageRuntime RuntimeOf(IReadOnlyDictionary<string, string> fields)
    {
        if (fields.TryGetValue("pluginRuntime", out string? runtime) &&
            runtime.Equals("nodejs", StringComparison.OrdinalIgnoreCase))
            return PackageRuntime.NodeJs;

        return fields.ContainsKey("pluginFileName") ? PackageRuntime.DotNet : PackageRuntime.Unknown;
    }

    /// <summary>
    /// The binary folders to try, best first, for this operating system. Official packages ship
    /// only Windows and macOS builds; on Linux a <c>pluginFolderLinux</c> wins when a package
    /// has one, then the macOS build, then the Windows build.
    /// </summary>
    public static IReadOnlyList<string> FolderKeys()
    {
        if (OperatingSystem.IsWindows())
            return ["pluginFolderWin", "pluginFolderMac"];
        if (OperatingSystem.IsMacOS())
            return ["pluginFolderMac", "pluginFolderWin"];
        return ["pluginFolderLinux", "pluginFolderMac", "pluginFolderWin"];
    }

    /// <summary>The file that starts the plugin, relative to the package root, or empty when it is not in the package.</summary>
    public static string EntryOf(IReadOnlyDictionary<string, string> fields, IReadOnlySet<string> names)
    {
        PackageRuntime runtime = RuntimeOf(fields);
        if (runtime == PackageRuntime.NodeJs)
        {
            fields.TryGetValue("entryPoint", out string? entry);
            entry = Normalize(entry);
            return entry.Length > 0 && names.Contains(entry) ? entry : "";
        }

        if (runtime != PackageRuntime.DotNet)
            return "";

        fields.TryGetValue("pluginFileName", out string? dll);
        dll = Normalize(dll);
        if (dll.Length == 0)
            return "";

        foreach (string key in FolderKeys())
        {
            if (!fields.TryGetValue(key, out string? folder))
                continue;

            folder = Normalize(folder);
            if (folder.Length == 0)
                continue;

            string path = folder + "/" + dll;
            if (names.Contains(path))
                return path;
        }

        return names.Contains(dll) ? dll : "";
    }

    /// <summary>Turns <c>./bin\win/</c> into <c>bin/win</c>. A <c>.</c> folder is the package root; <c>..</c> never leaves it.</summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";

        List<string> parts = [];
        foreach (string part in path.Trim().Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
                continue;

            if (part == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return string.Join('/', parts);
    }

    public static PackageInfo Describe(IReadOnlyDictionary<string, string> fields, string entry)
    {
        fields.TryGetValue("name", out string? name);
        fields.TryGetValue("displayName", out string? display);
        fields.TryGetValue("version", out string? version);
        return new PackageInfo
        {
            Name = name ?? "",
            DisplayName = string.IsNullOrEmpty(display) ? name ?? "" : display,
            Version = version ?? "",
            Runtime = RuntimeOf(fields),
            Entry = entry,
        };
    }

    /// <summary>Reads an installed package folder, or null when it is not a usable package.</summary>
    public static PackageInfo? ReadInstalled(string directory)
    {
        string metadata = Path.Combine(directory, "metadata", "LoupedeckPackage.yaml");
        if (!File.Exists(metadata))
            metadata = Path.Combine(directory, MetadataAtRoot);
        if (!File.Exists(metadata))
            return null;

        Dictionary<string, string> fields = Parse(File.ReadAllText(metadata));
        HashSet<string> names = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !path.StartsWith(".orig/", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        string entry = EntryOf(fields, names);
        PackageInfo info = Describe(fields, entry);
        return ValidName(info.Name) && entry.Length > 0 ? info : null;
    }
}
