namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

/// <summary>Finds programs on the PATH.</summary>
public static class Executables
{
    /// <summary>The full path of <paramref name="name"/> on the PATH, or null when it is not installed.</summary>
    public static string? Find(string name)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        string[] candidates = OperatingSystem.IsWindows() ? [name + ".exe", name + ".cmd", name] : [name];
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string candidate in candidates)
            {
                string full;
                try
                {
                    full = Path.Combine(directory.Trim('"'), candidate);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                if (File.Exists(full))
                    return full;
            }
        }

        // macOS apps started from Finder do not see the shell's PATH.
        if (OperatingSystem.IsMacOS())
        {
            foreach (string directory in (string[])["/opt/homebrew/bin", "/usr/local/bin", "/Library/Frameworks/Mono.framework/Versions/Current/Commands"])
            {
                string full = Path.Combine(directory, name);
                if (File.Exists(full))
                    return full;
            }
        }

        return null;
    }
}
