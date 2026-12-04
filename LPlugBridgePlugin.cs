using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge;

public sealed class LPlugBridgePlugin : LoupixPlugin
{
    public override PluginMetadata Metadata { get; } = new()
    {
        Id = "lplugbridge",
        Name = "LPlugBridge",
        Version = new Version(1, 0, 0),
        SdkVersion = SdkInfo.Version,
        Author = "",
        Description = ""
    };

    public override void Initialize(IPluginHost host)
    {
    }

    public override IEnumerable<IPluginCommand> GetCommands() => [];
}
