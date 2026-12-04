using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>
/// Runs one press action of an installed Loupedeck plugin. The plugin and action are command
/// parameters, filled in from the menu the bridge contributes.
/// </summary>
internal sealed class RunActionCommand(BridgeService bridge, IPluginLogger logger) : IDisplayCommand, IDisplayImageCommand, IParameterFormCommand
{
    public const string Name = "LPlugBridge.Run";

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = Name,
        DisplayName = "Loupedeck action",
        Group = "Loupedeck plugins",
        Description = "Runs an action of an installed Loupedeck plugin.",
        HiddenFromMenu = true,
        ParameterTemplate = "({Plugin},{Action},{Values})",
        Parameters =
        [
            new CommandParameter("Plugin", typeof(string)),
            new CommandParameter("Action", typeof(string)),
            ActionForm.Parameter,
        ],
        ButtonLayout = new ButtonLayoutDescriptor { Mode = ButtonLayoutMode.None },
    };

    public ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public Task<ParameterForm?> GetForm(ParameterFormRequest request) => ActionForm.GetAsync(bridge, request, null);

    public Task<ParameterForm?> FormValueChanged(ParameterFormRequest request, string fieldName) =>
        ActionForm.GetAsync(bridge, request, fieldName);

    public async Task Execute(CommandContext ctx)
    {
        try
        {
            if (!ActionRef.TryRead(ctx, bridge, out string plugin, out string action, out PluginSession? session))
                return;

            if (session == null)
            {
                logger.Warn($"{plugin} is not installed");
                return;
            }

            string? error = await session.ExecuteAsync(action);
            if (error != null)
                logger.Warn($"{plugin}: {action}: {error}");
        }
        catch (Exception ex)
        {
            logger.Error("running a Loupedeck action failed", ex);
        }
    }

    public string GetText(CommandContext ctx) =>
        ActionRef.TryRead(ctx, bridge, out _, out string action, out PluginSession? session) ? ActionTile.Text(session, action) : "";

    public bool RenderImage(CommandContext ctx, IRenderCanvas canvas) =>
        ActionRef.TryRead(ctx, bridge, out _, out string action, out PluginSession? session) && ActionTile.Draw(session, action, canvas);
}
