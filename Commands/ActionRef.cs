using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>Reads the plugin and action names a bridge command was bound with.</summary>
internal static class ActionRef
{
    public static bool TryRead(CommandContext ctx, out string plugin, out string action)
    {
        plugin = ctx.Parameters.Length > 0 ? ctx.Parameters[0] : "";
        action = ctx.Parameters.Length > 1 ? ctx.Parameters[1] : "";
        return plugin.Length > 0 && action.Length > 0;
    }

    public static Dictionary<string, string> Parameters(string plugin, string action) => new()
    {
        ["Plugin"] = plugin,
        ["Action"] = action,
    };
}
