using System.Globalization;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Packages;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge;

/// <summary>
/// The settings page: a path to install a <c>.lplug4</c> from, one section per installed
/// Loupedeck plugin with its state, and buttons to install, restart, remove, and log in to the
/// accounts a plugin asks for. The host rebuilds the page after every button, so it always
/// shows the current state.
/// </summary>
public sealed partial class LPlugBridgePlugin : IPluginSettingsPage, IPluginRequirements
{
    private const string PackagePathKey = "PackagePath";

    public IReadOnlyList<PluginSettingDescriptor> SettingsSchema
    {
        get
        {
            List<PluginSettingDescriptor> schema =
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

            foreach (PluginSession session in bridge.Sessions)
            {
                schema.Add(new PluginSettingDescriptor
                {
                    Key = "Package." + session.Package.Name,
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
            List<PluginSettingAction> actions = [new() { Label = Tr("Install"), Invoke = InstallAsync }];
            BridgeService? bridge = _bridge;
            if (bridge == null)
                return actions;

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

    private async Task<string> InstallAsync()
    {
        BridgeService? bridge = _bridge;
        string path = (_host?.Settings.Get<string>(PackagePathKey) ?? "").Trim().Trim('"');
        if (bridge == null || path.Length == 0)
            return Tr("Enter the path of a .lplug4 file first.");

        InstallResult result = await bridge.InstallAsync(path);
        if (!result.Ok)
            return Format("Not installed: {0}", result.Error);

        _host?.Settings.Remove(PackagePathKey);
        _host?.Settings.Save();
        RefreshRequirements();
        return Format("Installed {0}.", result.Name);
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
