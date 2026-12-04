using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Folders;

/// <summary>Opens Loupedeck folders and passes the plugins' folder and image events to the open ones.</summary>
internal sealed class FolderRegistry(BridgeService bridge, IPluginHost host, IPluginLogger logger)
{
    private readonly Lock _gate = new();
    private readonly List<LoupedeckFolderProvider> _open = [];

    public void Open(string plugin, string folder, string title)
    {
        PluginSession? session = bridge.Find(plugin);
        if (session?.Link == null)
        {
            logger.Warn($"{plugin} is not running; its folder cannot open");
            return;
        }

        LoupedeckFolderProvider provider = new(session, folder, title, host, logger, Close);
        lock (_gate)
        {
            _open.RemoveAll(p => p.PackageName == plugin && p.FolderName == folder);
            _open.Add(provider);
        }

        host.OpenFolder(provider);
    }

    public void OnFolderEvent(string plugin, string name, string folder)
    {
        foreach (LoupedeckFolderProvider provider in Matching(p => p.PackageName == plugin && p.FolderName == folder))
        {
            // The SDK has no call to close a folder from the plugin side; the user leaves it with Back.
            if (name == "FolderChanged")
                provider.Reload();
        }
    }

    public void OnActionChanged(string plugin, string action)
    {
        foreach (LoupedeckFolderProvider provider in Matching(p => p.PackageName == plugin))
            provider.Repaint(action);
    }

    private void Close(LoupedeckFolderProvider provider)
    {
        lock (_gate)
            _open.Remove(provider);
    }

    private List<LoupedeckFolderProvider> Matching(Func<LoupedeckFolderProvider, bool> predicate)
    {
        lock (_gate)
            return _open.Where(predicate).ToList();
    }
}
