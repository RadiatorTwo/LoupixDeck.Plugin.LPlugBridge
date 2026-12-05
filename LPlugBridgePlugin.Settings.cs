using System.Globalization;
using System.Runtime.CompilerServices;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Packages;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge;

/// <summary>
/// The settings page: one card per installed Loupedeck plugin with its state and its buttons
/// (restart, remove, log in to the accounts it asks for), and a button at the top that installs
/// a <c>.lplug4</c> picked in a file dialog. The page is rebuilt after every button and whenever
/// a plugin's state changes, so it always shows the current state. A host before SDK 1.39 has
/// no file dialog and no cards; there the page keeps its older form: a path field for the file
/// and all buttons in one list.
/// </summary>
public sealed partial class LPlugBridgePlugin : IPluginSettingsPage, IPluginRequirements
{
    private const string PackagePathKey = "PackagePath";

    /// <summary>
    /// Whether the host knows file-picking buttons and buttons in cards (SDK 1.39). The bridge
    /// does not ship the SDK, so <see cref="SdkInfo.Version"/> at run time is the host's.
    /// </summary>
    internal static bool HostHasFilePicker(Version hostSdk) => hostSdk >= new Version(1, 39);

    private static bool ModernHost => HostHasFilePicker(SdkInfo.Version);

    /// <summary>The marker of a plugin's card.</summary>
    internal static PluginSettingStatus StatusOf(SessionState state, PluginStatusInfo? status) => state switch
    {
        SessionState.Failed => PluginSettingStatus.Error,
        SessionState.Starting => PluginSettingStatus.Warning,
        SessionState.Running when status != null && status.Status.Length > 0 &&
                                  !status.Status.Equals("Normal", StringComparison.OrdinalIgnoreCase) => PluginSettingStatus.Warning,
        SessionState.Running => PluginSettingStatus.Ok,
        _ => PluginSettingStatus.None,
    };

    private static string SectionOf(string packageName) => "Package." + packageName;

    // Members added in SDK 1.39 are only touched in the NoInlining methods below, and those run
    // only on a 1.39 host: a host before 1.39 lacks them, and the runtime throws
    // MissingMethodException as soon as it compiles a method that refers to one.

    [MethodImpl(MethodImplOptions.NoInlining)]
    private PluginSettingDescriptor CardHeading(PluginSession session) => new()
    {
        Key = SectionOf(session.Package.Name),
        Label = $"{session.Package.DisplayName} {session.Package.Version}".TrimEnd(),
        Kind = PluginSettingKind.Heading,
        Description = Describe(session),
        Status = StatusOf(session.State, session.Status),
    };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private PluginSettingAction InstallFromFileAction() => new()
    {
        Label = "Install .lplug4…",
        Invoke = InstallAsync,
        PickFile = new PluginFilePick
        {
            Title = "Install a Loupedeck plugin",
            FilterName = "Loupedeck plugin",
            Extensions = ["lplug4"],
        },
        InvokeWithFile = InstallFromAsync,
    };

    public IReadOnlyList<PluginSettingDescriptor> SettingsSchema
    {
        get
        {
            List<PluginSettingDescriptor> schema = ModernHost
                ? []
                :
                [
                    new()
                    {
                        Key = "InstallHeading",
                        Label = "Install a Loupedeck plugin",
                        Kind = PluginSettingKind.Heading,
                        Description = "Plugins for the Loupedeck software come as .lplug4 files.",
                    },
                    new()
                    {
                        Key = PackagePathKey,
                        Label = ".lplug4 file",
                        Description = "Full path of the file, then press \"Install\".",
                    },
                ];

            BridgeService? bridge = _bridge;
            if (bridge == null)
                return schema;

            bool modern = ModernHost;
            foreach (PluginSession session in bridge.Sessions)
            {
                schema.Add(modern
                    ? CardHeading(session)
                    : new PluginSettingDescriptor
                    {
                        Key = SectionOf(session.Package.Name),
                        Label = $"{session.Package.DisplayName} {session.Package.Version}".TrimEnd(),
                        Kind = PluginSettingKind.Heading,
                        Description = Describe(session),
                    });
            }

            return schema;
        }
    }

    public IReadOnlyList<PluginSettingAction> SettingsActions
    {
        get
        {
            bool modern = ModernHost;
            List<PluginSettingAction> actions =
            [
                modern
                    ? InstallFromFileAction()
                    : new PluginSettingAction { Label = Tr("Install"), Invoke = InstallAsync },
            ];
            BridgeService? bridge = _bridge;
            if (bridge == null)
                return actions;

            if (modern)
            {
                foreach (PluginSession session in bridge.Sessions)
                    actions.AddRange(CardActions(session));

                return actions;
            }

            foreach (PluginSession session in bridge.Sessions)
            {
                string name = session.Package.Name;
                string display = session.Package.DisplayName;
                foreach (PreferenceInfo account in session.Preferences.Where(p => p.Kind.Contains("account", StringComparison.OrdinalIgnoreCase)))
                {
                    bool loggedIn = account.IsLoggedIn;
                    actions.Add(new PluginSettingAction
                    {
                        Label = Format(loggedIn ? "Log out of {0}" : "Log in to {0}", account.DisplayName),
                        Invoke = () => AccountAsync(name, account.Name, loggedIn ? "logout" : "login"),
                    });
                }

                actions.Add(new PluginSettingAction { Label = Format("Restart {0}", display), Invoke = () => RestartAsync(name) });
                actions.Add(new PluginSettingAction { Label = Format("Remove {0}", display), Invoke = () => RemoveAsync(name) });
            }

            return actions;
        }
    }

    /// <summary>
    /// The buttons in a plugin's card. The card names the plugin, so the labels do not. An
    /// iterator: its body (with the 1.39 members) is compiled only when a 1.39 host enumerates it.
    /// </summary>
    private IEnumerable<PluginSettingAction> CardActions(PluginSession session)
    {
        string name = session.Package.Name;
        string section = SectionOf(name);
        foreach (PreferenceInfo account in session.Preferences.Where(p => p.Kind.Contains("account", StringComparison.OrdinalIgnoreCase)))
        {
            bool loggedIn = account.IsLoggedIn;
            yield return new PluginSettingAction
            {
                Label = Format(loggedIn ? "Log out of {0}" : "Log in to {0}", account.DisplayName),
                Invoke = () => AccountAsync(name, account.Name, loggedIn ? "logout" : "login"),
                Section = section,
            };
        }

        yield return new PluginSettingAction { Label = "Restart", Invoke = () => RestartAsync(name), Section = section };
        yield return new PluginSettingAction
        {
            Label = "Remove",
            Invoke = () => RemoveAsync(name),
            Section = section,
            Confirm = Format("Remove {0} and its settings?", session.Package.DisplayName),
        };
    }

    public void OnSettingsSaved()
    {
    }

    public IReadOnlyList<PluginRequirement> GetRequirements()
    {
        List<PluginRequirement> requirements = [];
        BridgeService? bridge = _bridge;
        if (bridge == null)
            return requirements;

        if (!bridge.Host.NetHostPresent)
        {
            requirements.Add(new PluginRequirement
            {
                Id = "host",
                Name = Tr("Plugin host"),
                IsMet = false,
                Message = Tr("The plugin host is missing from this installation. Reinstall LPlugBridge."),
            });
        }

        IReadOnlyList<PluginSession> sessions = bridge.Sessions;
        if (sessions.Any(s => s.Package.Runtime == PackageRuntime.NodeJs))
        {
            requirements.Add(new PluginRequirement
            {
                Id = "node",
                Name = "Node.js",
                IsMet = Executables.Find("node") != null,
                Message = Tr("Node.js runs Loupedeck plugins written in JavaScript."),
                InstallHint = OperatingSystem.IsWindows() ? "winget install OpenJS.NodeJS.LTS"
                    : OperatingSystem.IsMacOS() ? "brew install node" : "sudo apt install nodejs",
            });
        }

        if (!OperatingSystem.IsWindows() &&
            sessions.Any(s => s.Package.Runtime == PackageRuntime.DotNet && HostLayout.IsFramework(s.EntryFile)))
        {
            requirements.Add(new PluginRequirement
            {
                Id = "mono",
                Name = "Mono",
                IsMet = Executables.Find("mono") != null,
                Message = Tr("Mono runs older Loupedeck plugins built for .NET Framework."),
                InstallHint = OperatingSystem.IsMacOS() ? "brew install mono" : "sudo apt install mono-complete",
            });
        }

        return requirements;
    }

    private string Describe(PluginSession session)
    {
        string state = session.State switch
        {
            SessionState.Running => Format("Running, {0} actions", session.Actions.Count.ToString(CultureInfo.CurrentCulture)),
            SessionState.Starting => Tr("Starting"),
            SessionState.Failed => Format("Not running: {0}", session.Problem),
            _ => Tr("Stopped"),
        };

        PluginStatusInfo? status = session.Status;
        if (status != null && status.Message.Length > 0 && !status.Status.Equals("Normal", StringComparison.OrdinalIgnoreCase))
            state += " · " + status.Message;

        return state;
    }

    /// <summary>Installs the file named in the path field (hosts without a file dialog).</summary>
    private async Task<string> InstallAsync()
    {
        string path = (_host?.Settings.Get<string>(PackagePathKey) ?? "").Trim().Trim('"');
        if (_bridge == null || path.Length == 0)
            return Tr("Enter the path of a .lplug4 file first.");

        (bool ok, string message) = await InstallCoreAsync(path);
        if (ok)
        {
            _host?.Settings.Remove(PackagePathKey);
            _host?.Settings.Save();
        }

        return message;
    }

    /// <summary>Installs the file the user picked in the file dialog.</summary>
    private async Task<string> InstallFromAsync(string path) => (await InstallCoreAsync(path)).Message;

    private async Task<(bool Ok, string Message)> InstallCoreAsync(string path)
    {
        BridgeService? bridge = _bridge;
        if (bridge == null)
            return (false, "");

        InstallResult result = await bridge.InstallAsync(path);
        if (!result.Ok)
            return (false, Format("Not installed: {0}", result.Error));

        RefreshRequirements();
        return (true, Format("Installed {0}.", result.Name));
    }

    private async Task<string> RestartAsync(string name)
    {
        BridgeService? bridge = _bridge;
        if (bridge == null)
            return "";

        await bridge.RestartAsync(name);
        return Format("Restarted {0}.", name);
    }

    private async Task<string> RemoveAsync(string name)
    {
        BridgeService? bridge = _bridge;
        if (bridge == null)
            return "";

        bool removed = await bridge.UninstallAsync(name);
        RefreshRequirements();
        return removed ? Format("Removed {0}.", name) : Format("{0} could not be removed completely.", name);
    }

    private async Task<string> AccountAsync(string package, string account, string action)
    {
        PluginLink? link = _bridge?.Find(package)?.Link;
        if (link == null)
            return Format("{0} is not running.", package);

        string? error = await link.PreferenceActionAsync(account, action);
        return error ?? Tr("Done. Finish the sign-in in the browser if one opened.");
    }

    private void RefreshRequirements()
    {
        try
        {
            _host?.RequestRequirementsRefresh();
        }
        catch (MissingMethodException)
        {
        }
    }

    private string Tr(string english) => _host?.Tr(english) ?? english;

    private string Format(string english, string value) =>
        string.Format(CultureInfo.CurrentCulture, Tr(english), value);
}
