using System.Text.Json;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>Reads the plugin and action names a bridge command was bound with.</summary>
internal static class ActionRef
{
    /// <summary>
    /// The plugin and the action as the plugin knows it. An action editor action carries the
    /// values of its form after a bar: <c>Name|{"control":"value"}</c>.
    /// </summary>
    public static bool TryRead(CommandContext ctx, out string plugin, out string action) =>
        TryRead(ctx.Parameters, out plugin, out action);

    public static bool TryRead(IReadOnlyList<string> parameters, out string plugin, out string action)
    {
        plugin = parameters.Count > 0 ? parameters[0] : "";
        action = parameters.Count > 1 ? parameters[1] : "";
        IReadOnlyDictionary<string, string> values = ParameterFormValues.Parse(parameters.Count > 2 ? parameters[2] : null);
        if (values.Count > 0 && !action.Contains('|'))
            action += "|" + JsonSerializer.Serialize(values);
        return plugin.Length > 0 && action.Length > 0;
    }

    /// <summary>The action without the value it is bound with.</summary>
    public static string BaseName(string action)
    {
        int bar = action.IndexOf('|');
        return bar < 0 ? action : action[..bar];
    }

    public static Dictionary<string, string> Parameters(string plugin, string action) => new()
    {
        ["Plugin"] = plugin,
        ["Action"] = action,
    };
}
