using System.IO.Compression;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

internal static class TestFiles
{
    public static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lplugbridge-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    public static void Write(ZipArchive archive, string name, string text)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using StreamWriter writer = new(entry.Open());
        writer.Write(text);
    }

    public static string NodePackage(string root)
    {
        string package = Path.Combine(root, "Demo.lplug4");
        using ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Create);
        Write(archive, "metadata/LoupedeckPackage.yaml",
            "name: Demo\ndisplayName: Demo\npluginRuntime: nodejs\nentryPoint: index.mjs\n");
        Write(archive, "index.mjs", "export {}\n");
        return package;
    }

    /// <summary>The repository root, found from the test binaries upwards.</summary>
    public static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "LoupixDeck.Plugin.LPlugBridge.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return directory.FullName;
    }

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    /// <summary>The built .NET plugin host (host/core output); the test project builds it.</summary>
    public static string HostBuild()
    {
        string path = Path.Combine(RepositoryRoot(), "host", "core", "bin", Configuration, "net10.0");
        Assert.True(File.Exists(Path.Combine(path, "LoupedeckHost.dll")), "the plugin host was not built: " + path);
        return path;
    }

    /// <summary>
    /// Packs the sample Loupedeck plugin (tests/SamplePlugin) into a .lplug4 the way the Loupedeck
    /// tools lay one out: metadata/, the action icons under actionicons/ and the binaries under bin/.
    /// </summary>
    /// <param name="framework">The .NET Framework 4.8 build instead of the .NET 10 one.</param>
    public static string SamplePackage(string root, bool framework = false)
    {
        string project = Path.Combine(RepositoryRoot(), "tests", "SamplePlugin");
        string dll = framework
            ? Path.Combine(project + ".Framework", "bin", Configuration, "SamplePlugin.dll")
            : Path.Combine(project, "bin", Configuration, "SamplePlugin.dll");
        Assert.True(File.Exists(dll), "the sample plugin was not built: " + dll);

        string package = Path.Combine(root, "Sample_1.0.lplug4");
        using ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(Path.Combine(project, "package", "metadata", "LoupedeckPackage.yaml"),
            "metadata/LoupedeckPackage.yaml");
        archive.CreateEntryFromFile(dll, "bin/SamplePlugin.dll");
        foreach (string icon in Directory.EnumerateFiles(Path.Combine(project, "package", "actionicons")))
            archive.CreateEntryFromFile(icon, "actionicons/" + Path.GetFileName(icon));
        return package;
    }

    /// <summary>
    /// Copies of the hosts where the bridge expects them: &lt;plugin folder&gt;/host/net, and
    /// host/net48 for .NET Framework plugins on Windows.
    /// </summary>
    public static string PluginFolderWithHost(string root)
    {
        string plugin = Path.Combine(root, "plugins", "lplugbridge");
        string hostBin = Path.Combine(RepositoryRoot(), "host", "core", "bin", Configuration);
        Copy(HostBuild(), Path.Combine(plugin, "host", "net"));
        if (OperatingSystem.IsWindows())
            Copy(Path.Combine(hostBin, "net48"), Path.Combine(plugin, "host", "net48"));
        return plugin;
    }

    private static void Copy(string source, string destination)
    {
        Assert.True(Directory.Exists(source), "not built: " + source);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
