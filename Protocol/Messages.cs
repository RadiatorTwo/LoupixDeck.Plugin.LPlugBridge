using System.Text.Json.Nodes;

namespace LoupixDeck.Plugin.LPlugBridge.Protocol;

/// <summary>One entry of a plugin's action list.</summary>
public sealed class ActionInfo
{
    /// <summary>The name the plugin knows the action by. Stable across restarts of the plugin.</summary>
    public required string Name { get; init; }

    public string DisplayName { get; init; } = "";
    public string Description { get; init; } = "";
    public string Group { get; init; } = "";

    /// <summary>True for a dial action (it turns), false for a press action.</summary>
    public bool Adjustment { get; init; }

    /// <summary>For a dial action: whether pressing the dial runs <see cref="ResetName"/>.</summary>
    public bool HasReset { get; init; }

    public string ResetName { get; init; } = "";

    /// <summary>The action opens one of the plugin's folders instead of running something.</summary>
    public bool IsFolder { get; init; }

    /// <summary>
    /// The form the user fills in when binding the action (<c>kind: editor</c>, with
    /// <c>controls</c>), or the choice list of a profile action (<c>kind: profile</c>). Null for a
    /// plain action.
    /// </summary>
    public JsonObject? Editor { get; init; }

    public string EditorKind => Editor?["kind"]?.GetValue<string>() ?? "";
}

/// <summary>What a plugin folder shows: action names per key, per dial turn and per dial press.</summary>
public sealed class FolderLayoutInfo
{
    public string Navigation { get; init; } = "";
    public IReadOnlyList<string> Buttons { get; init; } = [];
    public IReadOnlyList<string> Rotate { get; init; } = [];
    public IReadOnlyList<string> Press { get; init; } = [];
}

/// <summary>A plugin preference: today only accounts the user logs in to.</summary>
public sealed class PreferenceInfo
{
    public required string Name { get; init; }
    public string DisplayName { get; init; } = "";
    public string Kind { get; init; } = "";
    public bool IsRequired { get; init; }
    public bool IsLoggedIn { get; init; }
    public string UserName { get; init; } = "";
    public string LoginTitle { get; init; } = "";
    public string LogoutTitle { get; init; } = "";
}

/// <summary>A plugin's report about itself (Normal, Warning, Error), shown to the user.</summary>
public sealed class PluginStatusInfo
{
    public string Status { get; init; } = "";
    public string Message { get; init; } = "";
    public string SupportUrl { get; init; } = "";
    public string SupportUrlTitle { get; init; } = "";

    public bool IsError => Status.Equals("Error", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One choice in a list: what is stored, and what the user reads.</summary>
public sealed record Choice(string Value, string Label);

/// <summary>The state of an action editor form after the plugin saw the values.</summary>
public sealed class EditorState
{
    /// <summary>The value of each control, by control name.</summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>The items of each list control, by control name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> Lists { get; init; } =
        new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>For a profile action: the values the user picks from.</summary>
    public IReadOnlyList<Choice> Items { get; init; } = [];

    public string DisplayName { get; init; } = "";

    /// <summary>Controls the plugin enabled or disabled, by control name; a control not listed is enabled.</summary>
    public IReadOnlyDictionary<string, bool> Enabled { get; init; } = new Dictionary<string, bool>();
}
