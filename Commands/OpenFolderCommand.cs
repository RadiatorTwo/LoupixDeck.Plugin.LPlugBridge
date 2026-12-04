using LoupixDeck.Plugin.LPlugBridge.Folders;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>Opens a folder of an installed Loupedeck plugin on the touch screen.</summary>
internal sealed class OpenFolderCommand(BridgeService bridge, FolderRegistry folders) : IDisplayCommand, IDisplayImageCommand
{
    public const string Name = "LPlugBridge.Folder";

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = Name,
        DisplayName = "Loupedeck folder",
        Group = "Loupedeck plugins",
        Description = "Opens a folder of an installed Loupedeck plugin.",
        HiddenFromMenu = true,
        ParameterTemplate = "({Plugin},{Action})",
        Parameters =
        [
            new CommandParameter("Plugin", typeof(string)),
            new CommandParameter("Action", typeof(string)),
        ],
        ButtonLayout = new ButtonLayoutDescriptor { Mode = ButtonLayoutMode.None },
    };

    public ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public Task Execute(CommandContext ctx)
    {
        if (ActionRef.TryRead(ctx, out string plugin, out string folder))
            folders.Open(plugin, folder, ActionTile.Text(bridge.Find(plugin), folder));
        return Task.CompletedTask;
    }

    public string GetText(CommandContext ctx) =>
        ActionRef.TryRead(ctx, out string plugin, out string folder) ? ActionTile.Text(bridge.Find(plugin), folder) : "";

    public bool RenderImage(CommandContext ctx, IRenderCanvas canvas) =>
        ActionRef.TryRead(ctx, out string plugin, out string folder) && ActionTile.Draw(bridge.Find(plugin), folder, canvas);
}
