using System.Text.Json.Nodes;

namespace LoupixDeck.Plugin.LPlugBridge.Protocol;

/// <summary>The values of an action editor form.</summary>
internal static class EditorValues
{
    /// <summary>
    /// What an unopened form holds: the values the plugin set (a list's selected item, say) and
    /// the default of every other control that has one. Empty values are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Defaults(ActionInfo action, EditorState state)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (action.Editor?["controls"] is JsonArray controls)
        {
            foreach (JsonObject control in controls.OfType<JsonObject>())
            {
                if (PluginLink.Str(control["name"]) is { Length: > 0 } name
                    && PluginLink.Str(control["default"]) is { Length: > 0 } fallback)
                    values[name] = fallback;
            }
        }

        foreach ((string name, string value) in state.Values)
        {
            if (value.Length > 0)
                values[name] = value;
        }

        return values;
    }
}
