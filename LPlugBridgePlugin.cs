using LoupixDeck.Plugin.LPlugBridge.Commands;
using LoupixDeck.Plugin.LPlugBridge.Folders;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge;

/// <summary>
/// Runs plugins made for the Loupedeck software (<c>.lplug4</c>) and offers their actions as
/// LoupixDeck commands. Each Loupedeck plugin runs in a process of its own; see
/// <see cref="BridgeService"/>.
/// </summary>
public sealed partial class LPlugBridgePlugin : LoupixPlugin
{
    private IPluginHost? _host;
    private BridgeService? _bridge;
    private FolderRegistry? _folders;
    private List<IPluginCommand> _commands = [];
    private int _refreshQueued;

    public override PluginMetadata Metadata { get; } = new()
    {
        Id = "lplugbridge",
        Name = "LPlugBridge",
        Version = new Version(1, 0, 0),
        SdkVersion = SdkInfo.Version,
        Author = "RadiatorTwo",
        Description = "Runs plugins made for the Loupedeck software (.lplug4) on LoupixDeck."
    };

    public override void Initialize(IPluginHost host)
    {
        _host = host;
        string directory = Path.GetDirectoryName(typeof(LPlugBridgePlugin).Assembly.Location) ?? AppContext.BaseDirectory;
        _bridge = new BridgeService(directory, host.Logger, () => host.Input);
        _folders = new FolderRegistry(_bridge, host, host.Logger);
        _commands =
        [
            new RunActionCommand(_bridge, host.Logger),
            new AdjustActionCommand(_bridge, host.Logger),
            new OpenFolderCommand(_bridge, _folders),
        ];

        _bridge.Changed += OnBridgeChanged;
        _bridge.ActionChanged += OnActionChanged;
        _bridge.FolderEvent += _folders.OnFolderEvent;
        _bridge.Start();
    }

    public override IEnumerable<IPluginCommand> GetCommands() => _commands;

    public override void Shutdown()
    {
        BridgeService? bridge = _bridge;
        _bridge = null;
        if (bridge == null)
            return;

        bridge.Changed -= OnBridgeChanged;
        bridge.ActionChanged -= OnActionChanged;
        try
        {
            // The host calls this on the UI thread. Stopping on the thread pool keeps the awaits
            // inside from queueing onto the thread this call blocks.
            Task.Run(() => bridge.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException ex)
        {
            _host?.Logger.Error("stopping the Loupedeck plugins failed", ex.InnerException);
        }
    }

    private void OnBridgeChanged()
    {
        try
        {
            RequestMenuRefresh();
        }
        catch (MissingMethodException)
        {
            // Hosts before SDK 1.36 build the menu only when it opens.
        }

        try
        {
            RequestSettingsRefresh();
        }
        catch (MissingMethodException)
        {
            // Hosts before SDK 1.39 rebuild the settings page only after a button.
        }

        RefreshRequirements();
        QueueButtonRefresh();
    }

    // Separate, not inlined: a host without the member throws MissingMethodException when the
    // method that calls it is compiled, so the call must not sit in the method with the catch.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void RequestMenuRefresh() => _host?.RequestMenuRefresh();

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void RequestSettingsRefresh() => _host?.RequestSettingsRefresh();

    private void OnActionChanged(string plugin, string action)
    {
        _folders?.OnActionChanged(plugin, action);
        QueueButtonRefresh();
    }

    /// <summary>
    /// Repaints every bridge button once for a burst of changes: a plugin that redraws several
    /// actions at once (a clock, a meter) costs one repaint instead of one per action.
    /// </summary>
    private void QueueButtonRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            Interlocked.Exchange(ref _refreshQueued, 0);
            IPluginHost? host = _host;
            if (host == null)
                return;

            host.RequestButtonRefresh(RunActionCommand.Name);
            host.RequestButtonRefresh(AdjustActionCommand.Name);
            host.RequestButtonRefresh(OpenFolderCommand.Name);
        });
    }
}
