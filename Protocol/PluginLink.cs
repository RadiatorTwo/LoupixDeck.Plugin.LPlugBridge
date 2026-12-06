using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LoupixDeck.Plugin.LPlugBridge.Protocol;

/// <summary>
/// Speaks the Loupedeck plugin service protocol on an open WebSocket: JSON text messages shaped
/// <c>{id, name, messageType: Request|Response|Event, parameters}</c>. The plugin introduces
/// itself with <c>InitConnection</c>; after that the bridge sends requests and the plugin sends
/// events (keys to press, changed images, changed action lists).
/// </summary>
public sealed class PluginLink : IAsyncDisposable
{
    private const int MaxMessageBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private readonly WebSocket _socket;
    private readonly string _pluginName;
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonObject>> _waiting = [];
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private Task _reading = Task.CompletedTask;
    private int _nextId;

    private PluginLink(WebSocket socket, string pluginName)
    {
        _socket = socket;
        _pluginName = pluginName;
    }

    /// <summary>
    /// An event from the plugin: its name and parameters. Raised on the link's read loop, one at a
    /// time, in the order the plugin sent them. A handler must return quickly and must not wait
    /// for a request on this link: no response is read while it runs.
    /// </summary>
    public event Action<string, JsonObject>? EventReceived;

    /// <summary>Raised once when the connection ends, for whatever reason.</summary>
    public event Action? Closed;

    public bool IsOpen => _socket.State == WebSocketState.Open && !_closing.IsCancellationRequested;

    /// <summary>
    /// Waits for the plugin's <c>InitConnection</c> and checks its name and session token in
    /// constant time. Throws <see cref="IOException"/> when the plugin does not introduce itself
    /// correctly within <paramref name="timeout"/>.
    /// </summary>
    public static async Task<PluginLink> AcceptAsync(WebSocket socket, string token, string pluginName,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        PluginLink link = new(socket, pluginName);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        JsonObject? hello = await link.ReceiveAsync(limit.Token);
        JsonObject? parameters = hello?["parameters"] as JsonObject;
        bool ok = hello != null &&
                  Str(hello["name"]) == "InitConnection" &&
                  Str(hello["messageType"]) == "Request" &&
                  Same(Str(parameters?["sessionToken"]), token) &&
                  Str(parameters?["pluginName"]) == pluginName;

        await link.WriteAsync(new JsonObject
        {
            ["id"] = Int(hello?["id"]),
            ["name"] = "InitConnection",
            ["messageType"] = "Response",
            ["data"] = null,
            ["failed"] = !ok,
            ["errorCode"] = ok ? 0 : 10001,
            ["errorMessage"] = ok ? "" : "unknown plugin or token",
        }, limit.Token);

        if (!ok)
        {
            await link.DisposeAsync();
            throw new IOException("the plugin did not introduce itself");
        }

        link._reading = Task.Run(link.ReadLoopAsync, CancellationToken.None);
        return link;
    }

    public async Task<IReadOnlyList<ActionInfo>> GetActionListAsync()
    {
        JsonObject? data = await RequestAsync("GetActionList", Named()) as JsonObject;
        List<ActionInfo> actions = [];
        AddActions(actions, data?["commands"] as JsonArray, adjustment: false);
        AddActions(actions, data?["adjustments"] as JsonArray, adjustment: true);
        return actions;
    }

    /// <summary>Runs a press action. Returns the plugin's error message, or null when it ran.</summary>
    public Task<string?> ExecuteCommandAsync(string actionName) =>
        RunAsync("ExecuteCommand", Named(actionName));

    /// <summary>Turns a dial action by <paramref name="clicks"/>. Returns the plugin's error message, or null.</summary>
    public Task<string?> ExecuteAdjustmentAsync(string actionName, int clicks)
    {
        JsonObject parameters = Named(actionName);
        parameters["clicks"] = clicks;
        return RunAsync("ExecuteAdjustment", parameters);
    }

    public async Task<string?> GetActionTextAsync(string actionName)
    {
        JsonNode? data = await RequestAsync("GetActionText", Named(actionName));
        return data is JsonObject text ? Str(text["text"]) : Str(data);
    }

    /// <summary>The action's current image as encoded image bytes (PNG), or null when it has none.</summary>
    public async Task<byte[]?> GetActionImageAsync(string actionName)
    {
        string? url = Str(await RequestAsync("GetActionImage", Named(actionName)));
        if (string.IsNullOrEmpty(url))
            return null;

        int comma = url.IndexOf(',');
        if (!url.StartsWith("data:", StringComparison.Ordinal) || comma < 0 ||
            !url.AsSpan(0, comma).EndsWith(";base64", StringComparison.Ordinal))
            return null;

        try
        {
            return Convert.FromBase64String(url[(comma + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<PreferenceInfo>> GetPreferencesAsync()
    {
        List<PreferenceInfo> preferences = [];
        JsonNode? data;
        try
        {
            data = await RequestAsync("GetPreferences", Named());
        }
        catch (PluginException)
        {
            // A plugin that does not answer the request simply has no preferences.
            return preferences;
        }

        if (data is not JsonArray list)
            return preferences;

        foreach (JsonObject item in list.OfType<JsonObject>())
        {
            string? name = Str(item["name"]);
            if (string.IsNullOrEmpty(name))
                continue;

            preferences.Add(new PreferenceInfo
            {
                Name = name,
                DisplayName = Str(item["displayName"]) ?? name,
                Kind = Str(item["kind"]) ?? "",
                IsRequired = Bool(item["isRequired"]),
                IsLoggedIn = Bool(item["isLoggedIn"]),
                UserName = Str(item["userName"]) ?? "",
                LoginTitle = Str(item["loginTitle"]) ?? "",
                LogoutTitle = Str(item["logoutTitle"]) ?? "",
            });
        }

        return preferences;
    }

    /// <summary>Starts a login or logout (<paramref name="action"/>) of an account preference. Returns an error message, or null.</summary>
    public Task<string?> PreferenceActionAsync(string name, string action) =>
        RunAsync("PreferenceAction", new JsonObject { ["pluginName"] = _pluginName, ["name"] = name, ["action"] = action });

    /// <summary>Opens (activates), reads, or closes a plugin folder. Null when the plugin has no such folder.</summary>
    public async Task<FolderLayoutInfo?> FolderAsync(string request, string folder)
    {
        JsonObject parameters = Named();
        parameters["folder"] = folder;
        if (await RequestAsync(request, parameters) is not JsonObject data)
            return null;

        return new FolderLayoutInfo
        {
            Navigation = Str(data["navigation"]) ?? "",
            Buttons = Strings(data["buttons"]),
            Rotate = Strings(data["rotate"]),
            Press = Strings(data["press"]),
        };
    }

    /// <summary>The form of an action editor action, or the choices of a profile action, for these values.</summary>
    public async Task<EditorState?> GetEditorAsync(string actionName, IReadOnlyDictionary<string, string> values)
    {
        JsonObject parameters = Named(actionName);
        parameters["values"] = ToJson(values);
        return await RequestAsync("GetEditor", parameters) is JsonObject data ? ReadEditorState(data) : null;
    }

    /// <summary>Tells the plugin the user changed <paramref name="control"/>; the plugin may change other values in turn.</summary>
    public async Task<EditorState?> EditorValueChangedAsync(string actionName, string control,
        IReadOnlyDictionary<string, string> values)
    {
        JsonObject parameters = Named(actionName);
        parameters["control"] = control;
        parameters["values"] = ToJson(values);
        return await RequestAsync("EditorValueChanged", parameters) is JsonObject data ? ReadEditorState(data) : null;
    }

    private static EditorState ReadEditorState(JsonObject data)
    {
        Dictionary<string, IReadOnlyList<Choice>> lists = [];
        if (data["lists"] is JsonObject listObject)
        {
            foreach ((string control, JsonNode? list) in listObject)
                lists[control] = Choices((list as JsonObject)?["items"]);
        }

        Dictionary<string, bool> enabled = new(StringComparer.OrdinalIgnoreCase);
        if (data["enabled"] is JsonObject enabledObject)
        {
            foreach ((string control, JsonNode? on) in enabledObject)
                enabled[control] = Bool(on);
        }

        return new EditorState
        {
            Values = ReadValues(data["values"]),
            Lists = lists,
            Items = Choices(data["items"]),
            DisplayName = Str(data["displayName"]) ?? "",
            Enabled = enabled,
        };
    }

    /// <summary>Hands a <c>loupedeck:</c> sign-in link back to the plugin.</summary>
    public Task SendUrlCallbackAsync(string url) =>
        WriteAsync(Message("UrlCallback", "Event", new JsonObject { ["url"] = url }), _closing.Token);

    /// <summary>Asks the plugin to unload and close the connection, then waits briefly for it.</summary>
    public async Task StopAsync()
    {
        try
        {
            await WriteAsync(Message("StopPlugin", "Request", Named()), _closing.Token);
            await _reading.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException
                                       or TimeoutException or ObjectDisposedException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_closing.IsCancellationRequested)
            await _closing.CancelAsync();

        try
        {
            await _reading.WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
        }

        _socket.Dispose();
    }

    private async Task<string?> RunAsync(string request, JsonObject parameters)
    {
        try
        {
            await RequestAsync(request, parameters);
            return null;
        }
        catch (PluginException ex)
        {
            return ex.Message;
        }
    }

    private async Task<JsonNode?> RequestAsync(string name, JsonObject parameters)
    {
        int id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<JsonObject> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
            _waiting[id] = pending;

        try
        {
            JsonObject message = Message(name, "Request", parameters);
            message["id"] = id;
            await WriteAsync(message, _closing.Token);
            JsonObject response = await pending.Task.WaitAsync(RequestTimeout, _closing.Token);
            if (Bool(response["failed"]))
                throw new PluginException(Str(response["errorMessage"]) is { Length: > 0 } error ? error : name + " failed");

            return response["data"];
        }
        finally
        {
            lock (_gate)
                _waiting.Remove(id);
        }
    }

    private JsonObject Message(string name, string kind, JsonObject parameters) => new()
    {
        ["id"] = Interlocked.Increment(ref _nextId),
        ["name"] = name,
        ["messageType"] = kind,
        ["parameters"] = parameters,
    };

    private JsonObject Named(string? actionName = null)
    {
        JsonObject parameters = new() { ["pluginName"] = _pluginName };
        if (actionName != null)
            parameters["actionName"] = actionName;
        return parameters;
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (IsOpen)
            {
                JsonObject? message = await ReceiveAsync(_closing.Token);
                if (message == null)
                    break;

                string kind = Str(message["messageType"]) ?? "";
                if (kind == "Response")
                {
                    TaskCompletionSource<JsonObject>? pending;
                    lock (_gate)
                        _waiting.TryGetValue(Int(message["id"]), out pending);
                    pending?.TrySetResult(message);
                    continue;
                }

                // Node plugins send ActionTextChanged as a request; treat every non-response alike.
                string name = Str(message["name"]) ?? "";
                JsonObject parameters = message["parameters"] as JsonObject ?? [];
                try
                {
                    EventReceived?.Invoke(name, parameters);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[lplugbridge] event " + name + " failed: " + ex.Message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException
                                       or JsonException or ObjectDisposedException)
        {
        }
        finally
        {
            List<TaskCompletionSource<JsonObject>> pending;
            lock (_gate)
                pending = [.. _waiting.Values];
            foreach (TaskCompletionSource<JsonObject> item in pending)
                item.TrySetCanceled();

            if (!_closing.IsCancellationRequested)
                await _closing.CancelAsync();
            Closed?.Invoke();
        }
    }

    private async Task WriteAsync(JsonObject message, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _send.WaitAsync(cancellationToken);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
        finally
        {
            _send.Release();
        }
    }

    private async Task<JsonObject?> ReceiveAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        while (true)
        {
            WebSocketReceiveResult result = await _socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            if (message.Length + result.Count > MaxMessageBytes)
                throw new IOException("the plugin sent a message that is too large");

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
                break;
        }

        return message.Length == 0 ? null : JsonNode.Parse(message.ToArray()) as JsonObject;
    }

    private static void AddActions(List<ActionInfo> actions, JsonArray? items, bool adjustment)
    {
        if (items == null)
            return;

        foreach (JsonObject item in items.OfType<JsonObject>())
        {
            string? name = Str(item["name"]);
            if (string.IsNullOrEmpty(name))
                continue;

            actions.Add(new ActionInfo
            {
                Name = name,
                DisplayName = Str(item["displayName"]) is { Length: > 0 } display ? display : name,
                Description = Str(item["description"]) ?? "",
                Group = Str(item["groupName"]) ?? "",
                Adjustment = adjustment,
                HasReset = Bool(item["hasReset"]),
                ResetName = Str(item["resetCommandName"]) ?? "",
                IsFolder = Bool(item["folder"]),
                Editor = item["editor"]?.DeepClone() as JsonObject,
            });
        }
    }

    private static IReadOnlyList<Choice> Choices(JsonNode? node)
    {
        List<Choice> choices = [];
        if (node is not JsonArray items)
            return choices;

        foreach (JsonObject item in items.OfType<JsonObject>())
        {
            string? value = Str(item["value"]);
            if (value != null)
                choices.Add(new Choice(value, Str(item["label"]) ?? value));
        }

        return choices;
    }

    private static Dictionary<string, string> ReadValues(JsonNode? node)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        if (node is JsonObject map)
        {
            foreach ((string key, JsonNode? value) in map)
                values[key] = Str(value) ?? "";
        }

        return values;
    }

    private static JsonObject ToJson(IReadOnlyDictionary<string, string> values)
    {
        JsonObject map = [];
        foreach ((string key, string value) in values)
            map[key] = value;
        return map;
    }

    private static IReadOnlyList<string> Strings(JsonNode? node) =>
        node is JsonArray items ? items.Select(Str).Where(s => s != null).Select(s => s!).ToList() : [];

    /// <summary>A JSON scalar as text, or null for a missing value, null, an object or an array.</summary>
    internal static string? Str(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;

        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => value.ToJsonString(),
            _ => null,
        };
    }

    private static bool Bool(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(value.GetValue<string>(), out bool parsed) && parsed,
            _ => false,
        };

    private static int Int(JsonNode? node) =>
        int.TryParse(Str(node), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;

    private static bool Same(string? offered, string expected)
    {
        byte[] left = Encoding.UTF8.GetBytes(offered ?? "");
        byte[] right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private sealed class PluginException(string message) : Exception(message);
}
