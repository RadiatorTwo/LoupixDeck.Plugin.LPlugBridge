using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using LoupixDeck.Plugin.LPlugBridge.Protocol;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

public class ProtocolTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task APluginIntroducesItselfAndRunsAnAction()
    {
        using SessionListener listener = SessionListener.Start();
        using ClientWebSocket client = new();
        Task connected = client.ConnectAsync(new Uri(listener.Url), CancellationToken.None);
        WebSocket socket = await listener.AcceptAsync(Timeout, CancellationToken.None);
        await connected;

        TaskCompletionSource<JsonObject> executed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task speaking = FakePluginAsync(client, "secret", "Demo", executed);
        await using PluginLink link = await PluginLink.AcceptAsync(socket, "secret", "Demo", Timeout, CancellationToken.None);

        IReadOnlyList<ActionInfo> actions = await link.GetActionListAsync();
        Assert.Equal(["Go", "Turn"], actions.Select(a => a.Name).ToArray());
        Assert.True(actions[1].Adjustment);
        Assert.True(actions[1].HasReset);
        Assert.Equal("Live", await link.GetActionTextAsync("Go"));
        Assert.Equal([1, 2, 3], await link.GetActionImageAsync("Go"));

        Assert.Null(await link.ExecuteCommandAsync("Go"));
        JsonObject call = await executed.Task.WaitAsync(Timeout);
        Assert.Equal("Go", call["parameters"]!["actionName"]!.GetValue<string>());
        await speaking.WaitAsync(Timeout);
    }

    [Fact]
    public async Task AWrongTokenIsRefused()
    {
        using SessionListener listener = SessionListener.Start();
        using ClientWebSocket client = new();
        Task connected = client.ConnectAsync(new Uri(listener.Url), CancellationToken.None);
        WebSocket socket = await listener.AcceptAsync(Timeout, CancellationToken.None);
        await connected;

        await SendAsync(client, Hello("guess", "Demo"));

        await Assert.ThrowsAsync<IOException>(() =>
            PluginLink.AcceptAsync(socket, "secret", "Demo", Timeout, CancellationToken.None));
        JsonObject? reply = await ReadAsync(client);
        Assert.True(reply!["failed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task APluginThatRefusesPreferencesHasNone()
    {
        using SessionListener listener = SessionListener.Start();
        using ClientWebSocket client = new();
        Task connected = client.ConnectAsync(new Uri(listener.Url), CancellationToken.None);
        WebSocket socket = await listener.AcceptAsync(Timeout, CancellationToken.None);
        await connected;

        await SendAsync(client, Hello("secret", "Demo"));
        await using PluginLink link = await PluginLink.AcceptAsync(socket, "secret", "Demo", Timeout, CancellationToken.None);
        await ReadAsync(client);

        Task<IReadOnlyList<PreferenceInfo>> preferences = link.GetPreferencesAsync();
        JsonObject request = (await ReadAsync(client))!;
        Assert.Equal("GetPreferences", request["name"]!.GetValue<string>());
        await SendAsync(client, new JsonObject
        {
            ["id"] = request["id"]!.DeepClone(),
            ["name"] = "GetPreferences",
            ["messageType"] = "Response",
            ["failed"] = true,
            ["errorMessage"] = "unknown request GetPreferences",
        });

        Assert.Empty(await preferences.WaitAsync(Timeout));
    }

    private static JsonObject Hello(string token, string plugin) => new()
    {
        ["id"] = 1,
        ["name"] = "InitConnection",
        ["messageType"] = "Request",
        ["parameters"] = new JsonObject { ["sessionToken"] = token, ["pluginName"] = plugin },
    };

    /// <summary>Answers the way the plugin host does, until it has run one command.</summary>
    private static async Task FakePluginAsync(ClientWebSocket socket, string token, string plugin,
        TaskCompletionSource<JsonObject> executed)
    {
        await SendAsync(socket, Hello(token, plugin));
        while (socket.State == WebSocketState.Open)
        {
            JsonObject? message = await ReadAsync(socket);
            if (message == null)
                return;
            if (message["messageType"]?.GetValue<string>() != "Request")
                continue;

            string name = message["name"]!.GetValue<string>();
            JsonNode? data = name switch
            {
                "GetActionList" => new JsonObject
                {
                    ["commands"] = new JsonArray(new JsonObject { ["name"] = "Go", ["displayName"] = "Go", ["groupName"] = "Demo" }),
                    ["adjustments"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "Turn", ["displayName"] = "Turn", ["hasReset"] = true, ["resetCommandName"] = "Turn_RESET",
                    }),
                },
                "GetActionText" => new JsonObject { ["text"] = "Live" },
                "GetActionImage" => "data:image/png;base64," + Convert.ToBase64String([1, 2, 3]),
                _ => true,
            };

            await SendAsync(socket, new JsonObject
            {
                ["id"] = message["id"]!.DeepClone(),
                ["name"] = name,
                ["messageType"] = "Response",
                ["data"] = data,
                ["failed"] = false,
            });

            if (name == "ExecuteCommand")
            {
                executed.TrySetResult(message);
                return;
            }
        }
    }

    private static Task SendAsync(ClientWebSocket socket, JsonObject body) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(body.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonObject?> ReadAsync(ClientWebSocket socket)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
                break;
        }

        return JsonNode.Parse(message.ToArray()) as JsonObject;
    }
}
