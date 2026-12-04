using System.Text;
using LoupixDeck.Plugin.LPlugBridge.Packages;

namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

/// <summary>The program and leading arguments that start one Loupedeck plugin.</summary>
public sealed class LaunchCommand
{
    public required string FileName { get; init; }
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>True when Mono runs the host: it then gets its own registry folder.</summary>
    public bool Mono { get; init; }
}

/// <summary>
/// Where the separate plugin host programs sit inside this plugin's folder, and which one runs
/// a given Loupedeck plugin:
/// <list type="bullet">
/// <item><c>host/net</c>: the .NET host for plugins built for .NET 8 or later, on every system.</item>
/// <item><c>host/net48</c>: the .NET Framework host, for older plugins on Windows.</item>
/// <item><c>host/mono</c>: the same host built for Mono, for older plugins on Linux and macOS.</item>
/// </list>
/// The hosts are GPL-3 programs of their own; this plugin only starts them.
/// </summary>
public sealed class HostLayout(string root)
{
    public string Root { get; } = root;

    public string NetDirectory => Path.Combine(Root, "net");

    public string MonoDirectory => Path.Combine(Root, "mono");

    public string FrameworkDirectory => Path.Combine(Root, "net48");

    /// <summary>The assembly that carries <c>Loupedeck.LinuxHost.ProcessShim</c>, the target of the opener rewrite.</summary>
    public string ShimAssembly => Path.Combine(NetDirectory, "PluginApi.dll");

    public bool NetHostPresent => File.Exists(Path.Combine(NetDirectory, "LoupedeckHost.dll"));

    /// <summary>The stand-in DLLs a .NET plugin is pointed at: the Mono build for a .NET Framework plugin.</summary>
    public string? StandInDirectory(string entryFile)
    {
        if (IsFramework(entryFile) && File.Exists(Path.Combine(MonoDirectory, "WindowsInput.dll")))
            return MonoDirectory;

        return Directory.Exists(NetDirectory) ? NetDirectory : null;
    }

    /// <summary>
    /// The program that runs a plugin, or null when none is available on this system. A Node
    /// plugin runs under <c>node</c>. A .NET Framework plugin runs under the .NET Framework host
    /// on Windows and under Mono elsewhere, when those are there; otherwise, and for every other
    /// .NET plugin, the .NET host runs it.
    /// </summary>
    public LaunchCommand? Decide(PackageRuntime runtime, string entryFile)
    {
        if (runtime == PackageRuntime.NodeJs)
        {
            string? node = Executables.Find("node");
            return node == null ? null : new LaunchCommand { FileName = node, Arguments = [entryFile] };
        }

        if (runtime != PackageRuntime.DotNet)
            return null;

        if (IsFramework(entryFile))
        {
            string frameworkHost = Path.Combine(FrameworkDirectory, "LoupedeckHost.exe");
            if (OperatingSystem.IsWindows() && File.Exists(frameworkHost))
                return new LaunchCommand { FileName = frameworkHost, Arguments = [entryFile] };

            string monoHost = Path.Combine(MonoDirectory, "LoupedeckHost.exe");
            string? mono = OperatingSystem.IsWindows() ? null : Executables.Find("mono");
            if (mono != null && File.Exists(monoHost))
                return new LaunchCommand { FileName = mono, Arguments = [monoHost, entryFile], Mono = true };
        }

        // A self-contained build brings its own launcher; a framework-dependent one needs dotnet.
        string appHost = Path.Combine(NetDirectory, OperatingSystem.IsWindows() ? "LoupedeckHost.exe" : "LoupedeckHost");
        if (File.Exists(appHost) && Runnable(appHost))
            return new LaunchCommand { FileName = appHost, Arguments = [entryFile] };

        string? dotnet = Executables.Find("dotnet");
        if (dotnet == null || !NetHostPresent)
            return null;

        return new LaunchCommand
        {
            FileName = dotnet,
            Arguments = [Path.Combine(NetDirectory, "LoupedeckHost.dll"), entryFile],
        };
    }

    /// <summary>
    /// True when the launcher can be started. A zip unpacked without its permissions leaves it
    /// without the execute bit on Linux and macOS: it is set again here, or dotnet runs the host.
    /// </summary>
    private static bool Runnable(string path)
    {
        if (OperatingSystem.IsWindows())
            return true;

        try
        {
            UnixFileMode mode = File.GetUnixFileMode(path);
            const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if ((mode & UnixFileMode.UserExecute) == 0)
                File.SetUnixFileMode(path, mode | execute);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when the assembly was built for .NET Framework (its target framework attribute says so).</summary>
    public static bool IsFramework(string assemblyPath)
    {
        if (string.IsNullOrEmpty(assemblyPath) || !File.Exists(assemblyPath))
            return false;

        byte[] data = File.ReadAllBytes(assemblyPath);
        return data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(".NETFramework,Version=")) >= 0;
    }
}
