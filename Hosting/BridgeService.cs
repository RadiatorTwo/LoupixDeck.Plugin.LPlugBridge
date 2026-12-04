using LoupixDeck.Plugin.LPlugBridge.Packages;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

/// <summary>
/// Owns every installed Loupedeck plugin and its session. Packages live outside this plugin's
/// own folder (<c>&lt;LoupixDeck config&gt;/lplugbridge/packages</c>), because LoupixDeck replaces
/// that folder when the bridge is updated.
/// </summary>
public sealed class BridgeService : IAsyncDisposable
{
    private readonly IPluginLogger _logger;
    private readonly Func<IPluginInput?> _input;
    private readonly ProcessTracker _tracker;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PluginSession> _sessions = new(StringComparer.Ordinal);

    public BridgeService(string pluginDirectory, IPluginLogger logger, Func<IPluginInput?> input)
    {
        _logger = logger;
        _input = input;
        Host = new HostLayout(Path.Combine(pluginDirectory, "host"));
        DataRoot = DataRootFor(pluginDirectory);
        PackagesRoot = Path.Combine(DataRoot, "packages");
        _tracker = new ProcessTracker(Path.Combine(DataRoot, "processes.txt"));
    }

    public HostLayout Host { get; }

    public string DataRoot { get; }

    public string PackagesRoot { get; }

    /// <summary>A session's state, action list or status changed, or a package came or went.</summary>
    public event Action? Changed;

    /// <summary>The text or image of an action changed: package name, action name.</summary>
    public event Action<string, string>? ActionChanged;

    /// <summary>A plugin folder changed or asked to close: package name, event name, folder name.</summary>
    public event Action<string, string, string>? FolderEvent;

    public IReadOnlyList<PluginSession> Sessions
    {
        get
        {
            lock (_gate)
                return [.. _sessions.Values.OrderBy(s => s.Package.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    public PluginSession? Find(string packageName)
    {
        lock (_gate)
            return _sessions.GetValueOrDefault(packageName);
    }

    /// <summary>Ends processes a killed LoupixDeck left behind, then starts every installed package.</summary>
    public void Start()
    {
        int ended = _tracker.EndLeftovers();
        if (ended > 0)
            _logger.Info($"ended {ended} plugin process(es) left over from the last run");

        if (!Directory.Exists(PackagesRoot))
            return;

        foreach (string directory in Directory.EnumerateDirectories(PackagesRoot))
        {
            if (Path.GetFileName(directory).StartsWith('.'))
                continue;

            PackageInfo? package = LoupedeckPackage.ReadInstalled(directory);
            if (package == null)
            {
                _logger.Warn($"{Path.GetFileName(directory)} is not a usable Loupedeck plugin package");
                continue;
            }

            StartSession(package, directory);
        }
    }

    /// <summary>Installs or replaces a package and starts it. Returns a message for the user.</summary>
    public async Task<InstallResult> InstallAsync(string packagePath)
    {
        // The package name is only known after reading it; stop a running copy first so its files can be replaced.
        string? name = PeekName(packagePath);
        if (name != null)
            await StopSessionAsync(name);

        InstallResult result = await Task.Run(() => PackageInstaller.Install(packagePath, PackagesRoot, Host));
        if (!result.Ok)
        {
            _logger.Warn($"install of {packagePath} failed: {result.Error}");
            if (name != null)
                RestartFromDisk(name);
            return result;
        }

        _logger.Info($"installed {result.Name} ({result.Runtime}); {result.OpenersRewritten} opener(s) rewritten, " +
                     $"{result.ReferencesSwapped} reference(s) pointed at stand-ins");
        RestartFromDisk(result.Name);
        return result;
    }

    public async Task<bool> UninstallAsync(string packageName)
    {
        await StopSessionAsync(packageName);
        bool removed = await Task.Run(() => PackageInstaller.Uninstall(PackagesRoot, packageName));
        Changed?.Invoke();
        return removed;
    }

    public async Task RestartAsync(string packageName)
    {
        await StopSessionAsync(packageName);
        RestartFromDisk(packageName);
    }

    public async ValueTask DisposeAsync()
    {
        List<PluginSession> sessions;
        lock (_gate)
        {
            sessions = [.. _sessions.Values];
            _sessions.Clear();
        }

        await Task.WhenAll(sessions.Select(s => s.DisposeAsync().AsTask()));
    }

    private void RestartFromDisk(string packageName)
    {
        string directory = Path.Combine(PackagesRoot, packageName);
        PackageInfo? package = Directory.Exists(directory) ? LoupedeckPackage.ReadInstalled(directory) : null;
        if (package != null)
            StartSession(package, directory);
        Changed?.Invoke();
    }

    private void StartSession(PackageInfo package, string directory)
    {
        PluginSession session = new(package, directory, Host, _tracker, _logger, _input);
        session.Changed += _ => Changed?.Invoke();
        session.ActionChanged += (s, action) => ActionChanged?.Invoke(s.Package.Name, action);
        session.FolderEvent += (s, name, folder) => FolderEvent?.Invoke(s.Package.Name, name, folder);
        lock (_gate)
            _sessions[package.Name] = session;
        session.Start();
    }

    private async Task StopSessionAsync(string packageName)
    {
        PluginSession? session;
        lock (_gate)
        {
            if (!_sessions.Remove(packageName, out session))
                return;
        }

        await session.DisposeAsync();
    }

    private static string? PeekName(string packagePath)
    {
        try
        {
            using System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(packagePath);
            System.IO.Compression.ZipArchiveEntry? entry = archive.GetEntry(LoupedeckPackage.MetadataPath)
                                                          ?? archive.GetEntry(LoupedeckPackage.MetadataAtRoot);
            if (entry == null)
                return null;

            using StreamReader reader = new(entry.Open());
            LoupedeckPackage.Parse(reader.ReadToEnd()).TryGetValue("name", out string? name);
            return LoupedeckPackage.ValidName(name) ? name : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// <c>&lt;config&gt;/lplugbridge</c> next to the <c>plugins</c> folder this plugin was loaded from,
    /// or under the default LoupixDeck config folder when it was loaded from elsewhere.
    /// </summary>
    private static string DataRootFor(string pluginDirectory)
    {
        DirectoryInfo? plugins = Directory.GetParent(Path.TrimEndingDirectorySeparator(pluginDirectory));
        if (plugins is { Name: "plugins", Parent: not null })
            return Path.Combine(plugins.Parent.FullName, "lplugbridge");

        string home = Environment.GetEnvironmentVariable("HOME")
                      ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config", "LoupixDeck", "lplugbridge");
    }
}
