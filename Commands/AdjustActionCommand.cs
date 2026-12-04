using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>
/// Turns one dial action of an installed Loupedeck plugin. Pressing the dial runs the action's
/// reset when it has one.
/// </summary>
internal sealed class AdjustActionCommand(BridgeService bridge, IPluginLogger logger) : IAdjustmentCommand, IDisplayCommand, IDisplayImageCommand, IParameterFormCommand
{
    public const string Name = "LPlugBridge.Adjust";

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = Name,
        DisplayName = "Loupedeck dial action",
        Group = "Loupedeck plugins",
        Description = "Turns a dial action of an installed Loupedeck plugin.",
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

    public ButtonTargets SupportedTargets => ButtonTargets.RotaryEncoder;

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public Task<ParameterForm?> GetForm(ParameterFormRequest request) => ActionForm.GetAsync(bridge, request, null);

    public Task<ParameterForm?> FormValueChanged(ParameterFormRequest request, string fieldName) =>
        ActionForm.GetAsync(bridge, request, fieldName);

    public Task Execute(CommandContext ctx) => ApplyReset(ctx);

    public async Task ApplyAdjustment(CommandContext ctx, int ticks)
    {
        try
        {
            if (ticks == 0 || !ActionRef.TryRead(ctx, out string plugin, out string action))
                return;

            PluginSession? session = bridge.Find(plugin);
            if (session == null)
                return;

            string? error = await session.AdjustAsync(action, ticks);
            if (error != null)
                logger.Warn($"{plugin}: {action}: {error}");
        }
        catch (Exception ex)
        {
            logger.Error("turning a Loupedeck dial action failed", ex);
        }
    }

    public async Task ApplyReset(CommandContext ctx)
    {
        try
        {
            if (!ActionRef.TryRead(ctx, out string plugin, out string action))
                return;

            PluginSession? session = bridge.Find(plugin);
            string listed = ActionRef.BaseName(action);
            ActionInfo? info = session?.Actions.FirstOrDefault(a => a.Name == listed);
            if (session == null || info is not { HasReset: true })
                return;

            // A bound value goes with the reset too: the plugin reads "Name|value_RESET".
            string reset = listed == action && info.ResetName.Length > 0 ? info.ResetName : action + "_RESET";
            string? error = await session.ExecuteAsync(reset);
            session.Refresh(action);
            if (error != null)
                logger.Warn($"{plugin}: {reset}: {error}");
        }
        catch (Exception ex)
        {
            logger.Error("resetting a Loupedeck dial action failed", ex);
        }
    }

    /// <summary>The plugin reports a dial's text as "name\nvalue"; the value is the part after the line break.</summary>
    public string? GetValueText(CommandContext ctx)
    {
        if (!ActionRef.TryRead(ctx, out string plugin, out string action))
            return null;

        string text = ActionTile.Text(bridge.Find(plugin), action);
        int lineBreak = text.IndexOf('\n');
        return lineBreak >= 0 ? text[(lineBreak + 1)..] : null;
    }

    public string GetText(CommandContext ctx) =>
        ActionRef.TryRead(ctx, out string plugin, out string action) ? ActionTile.Text(bridge.Find(plugin), action) : "";

    public bool RenderImage(CommandContext ctx, IRenderCanvas canvas) =>
        ActionRef.TryRead(ctx, out string plugin, out string action) && ActionTile.Draw(bridge.Find(plugin), action, canvas);
}
