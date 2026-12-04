using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>
/// Draws a Loupedeck action on a key: the plugin's own image, else the package icon with the
/// action's text, else the text alone.
/// </summary>
internal static class ActionTile
{
    private static readonly PluginColor Background = PluginColor.FromRgb(24, 24, 24);

    /// <summary>The text an action shows: the plugin's live text, or the name it is listed under.</summary>
    public static string Text(PluginSession? session, string actionName)
    {
        if (session == null)
            return actionName;

        string? text = session.GetText(actionName);
        if (!string.IsNullOrEmpty(text))
            return text;

        ActionInfo? listed = session.Actions.FirstOrDefault(a => a.Name == actionName);
        // An action editor action is listed once, whatever its form holds.
        if (listed == null && actionName.Contains("|{", StringComparison.Ordinal))
            listed = session.Actions.FirstOrDefault(a => a.Name == ActionRef.BaseName(actionName));
        return listed?.DisplayName ?? DisplayNameFromKey(actionName);
    }

    public static bool Draw(PluginSession? session, string actionName, IRenderCanvas canvas)
    {
        if (session?.GetImage(actionName) is { Length: > 0 } image)
        {
            canvas.DrawImage(image, 0, 0, canvas.Width, canvas.Height);
            return true;
        }

        canvas.Clear(Background);
        if (session?.GetPackageIcon(actionName) is { } icon)
        {
            // The package icon above, the live label below, as Loupedeck draws it.
            int pad = Math.Max(2, canvas.Width / 16);
            int label = canvas.Height * 3 / 10;
            canvas.DrawImage(icon, pad, pad, canvas.Width - (2 * pad), canvas.Height - label - pad);
            canvas.DrawText(Text(session, actionName), 2, canvas.Height - label, canvas.Width - 4, label - 2,
                PluginColor.White, 11f, TextHAlign.Center, TextVAlign.Middle);
            return true;
        }


        canvas.DrawText(Text(session, actionName), 4, 4, canvas.Width - 8, canvas.Height - 8,
            PluginColor.White, 13f, bold: false);
        return true;
    }

    /// <summary>A readable fallback for an action name such as <c>Namespace.Class|parameter</c>.</summary>
    private static string DisplayNameFromKey(string actionName)
    {
        int bar = actionName.IndexOf('|');
        if (bar >= 0 && bar + 1 < actionName.Length)
            return actionName[(bar + 1)..];

        int dot = actionName.LastIndexOf('.');
        return dot >= 0 && dot + 1 < actionName.Length ? actionName[(dot + 1)..] : actionName;
    }
}
