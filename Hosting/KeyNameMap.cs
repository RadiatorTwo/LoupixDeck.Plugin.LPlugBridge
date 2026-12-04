namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

/// <summary>
/// Translates the key names the plugin host sends (<c>"ctrl+shift+m"</c>, <c>"bracketleft"</c>,
/// <c>"nextsong"</c>) to the names LoupixDeck's input path knows. Most names are already the
/// same or an alias LoupixDeck accepts; only the ones that differ are listed.
/// </summary>
public static class KeyNameMap
{
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["equal"] = "equals",
        ["bracketleft"] = "leftbracket",
        ["bracketright"] = "rightbracket",
        ["nextsong"] = "nexttrack",
        ["previoussong"] = "prevtrack",
        ["stop"] = "mediastop",
    };

    public static string Key(string key) => Renamed.TryGetValue(key.Trim(), out string? name) ? name : key.Trim();

    /// <summary>
    /// Translates each key of a <c>+</c>-separated combination. An empty segment between two
    /// separators is the plus key itself, as in <c>"ctrl++"</c>.
    /// </summary>
    public static string Combination(string combination)
    {
        string[] parts = combination.Split('+');
        List<string> keys = [];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Trim().Length > 0)
            {
                keys.Add(Key(parts[i]));
                continue;
            }

            if (i + 1 < parts.Length)
            {
                keys.Add("+");
                i++;
            }
        }

        // Joining ["ctrl", "+"] gives "ctrl++", which LoupixDeck reads back as Ctrl and plus.
        return string.Join('+', keys);
    }
}
