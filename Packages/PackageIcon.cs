using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Packages;

/// <summary>
/// The picture a Loupedeck package ships for an action in its <c>actionicons</c> or
/// <c>actionsymbols</c> folder, as the file's bytes (SVG or PNG).
/// </summary>
internal static class PackageIcon
{
    private static readonly string[] Folders = ["actionicons", "actionsymbols"];
    private static readonly string[] Extensions = [".svg", ".png"];

    /// <summary>
    /// The package file for an action, or null. A <c>Class|value</c> action looks for
    /// <c>Class___value</c>, then for the class. An action editor action (<c>Name|{...}</c>)
    /// looks for its name only.
    /// </summary>
    public static string? Find(string packageDirectory, string actionName)
    {
        if (string.IsNullOrEmpty(packageDirectory) || string.IsNullOrEmpty(actionName))
            return null;

        foreach (string name in Candidates(actionName))
        {
            foreach (string folder in Folders)
            {
                foreach (string extension in Extensions)
                {
                    string path = Path.Combine(packageDirectory, folder, name + extension);
                    if (File.Exists(path))
                        return path;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The bytes of the action's package icon, or null when there is none, it cannot be read, or it
    /// is SVG and the host draws no SVG (before SDK 1.39).
    /// </summary>
    public static byte[]? Read(string packageDirectory, string actionName)
    {
        string? path = Find(packageDirectory, actionName);
        if (path == null || (IsSvg(path) && !HostDrawsSvg))
            return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return bytes.Length > 0 ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool HostDrawsSvg => SdkInfo.Version >= new Version(1, 39);

    private static bool IsSvg(string path) => path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Candidates(string actionName)
    {
        int bar = actionName.IndexOf('|');
        if (bar < 0)
        {
            yield return actionName;
            yield break;
        }

        string type = actionName[..bar];
        string value = actionName[(bar + 1)..];
        if (value.Length > 0 && !value.StartsWith('{') && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            yield return type + "___" + value;
        yield return type;
    }
}
