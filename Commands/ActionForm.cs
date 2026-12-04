using System.Globalization;
using System.Text.Json.Nodes;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Commands;

/// <summary>
/// The form of a Loupedeck action editor action, as a LoupixDeck parameter form. The controls come
/// from the action list; their items, values and enabled state from the plugin for the values the
/// user entered so far.
/// </summary>
internal static class ActionForm
{
    /// <summary>The bridge commands' form parameter. Its value is the JSON of the form's values.</summary>
    public static CommandParameter Parameter => new("Values", typeof(string)) { IsForm = true };

    public static async Task<ParameterForm?> GetAsync(BridgeService bridge, ParameterFormRequest request, string? changedField)
    {
        if (request.Parameters.Length < 2)
            return null;

        string action = ActionRef.BaseName(request.Parameters[1]);
        PluginSession? session = bridge.Find(request.Parameters[0]);
        ActionInfo? info = session?.Actions.FirstOrDefault(a => a.Name == action);
        if (session == null || info?.EditorKind != "editor" || info.Editor?["controls"] is not JsonArray controls)
            return null;

        EditorState? state = await session.GetEditorAsync(action, request.Values, changedField);
        return state == null ? null : Build(controls, request.Values, state);
    }

    /// <summary>Turns the plugin's controls into form fields.</summary>
    internal static ParameterForm Build(JsonArray controls, IReadOnlyDictionary<string, string> entered, EditorState state)
    {
        List<FormField> fields = [];
        foreach (JsonObject control in controls.OfType<JsonObject>())
        {
            string name = PluginLink.Str(control["name"]) ?? "";
            string kind = PluginLink.Str(control["kind"]) ?? "";
            // A button is an action inside the form; the inspector has no place for it.
            if (name.Length == 0 || kind == "button")
                continue;

            FormFieldKind fieldKind = Kind(kind, control);
            // The plugin's value wins (it may set one in answer to another control); a control the
            // user never touched starts with the plugin's default.
            string? value = state.Values.TryGetValue(name, out string? current) ? current
                : entered.ContainsKey(name) ? null
                : PluginLink.Str(control["default"]);

            fields.Add(new FormField
            {
                Name = name,
                Label = PluginLink.Str(control["label"]) is { Length: > 0 } label ? label : name,
                Kind = fieldKind,
                Description = PluginLink.Str(control["description"]) is { Length: > 0 } description ? description : null,
                Placeholder = PluginLink.Str(control["placeholder"]),
                Required = control["required"]?.GetValueKind() == System.Text.Json.JsonValueKind.True,
                Enabled = !state.Enabled.TryGetValue(name, out bool enabled) || enabled,
                Value = value,
                Choices = state.Lists.TryGetValue(name, out IReadOnlyList<Choice>? items)
                    ? items.Select(i => new FormChoice(i.Value, i.Label)).ToList()
                    : [],
                Minimum = Number(control["min"]),
                Maximum = Number(control["max"]),
                Step = Number(control["step"]),
            });
        }

        return new ParameterForm { Fields = fields };
    }

    private static FormFieldKind Kind(string kind, JsonObject control) => kind switch
    {
        "list" => FormFieldKind.Choice,
        "check" => FormFieldKind.Check,
        "slider" => FormFieldKind.Slider,
        "key" => FormFieldKind.Key,
        "file" => FormFieldKind.File,
        "directory" => FormFieldKind.Directory,
        "number" => IsWhole(control) ? FormFieldKind.Integer : FormFieldKind.Number,
        "text" => (PluginLink.Str(control["format"]) ?? "") switch
        {
            "integer" => FormFieldKind.Integer,
            "number" => FormFieldKind.Number,
            _ => FormFieldKind.Text,
        },
        _ => FormFieldKind.Text,
    };

    /// <summary>A number selector whose bounds and step are whole numbers takes whole numbers.</summary>
    private static bool IsWhole(JsonObject control) =>
        new[] { control["min"], control["max"], control["step"] }
            .All(n => Number(n) is not { } d || Math.Abs(d % 1) < 1e-9);

    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;

        if (value.TryGetValue(out double d))
            return d;

        return value.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
            ? d
            : null;
    }
}
