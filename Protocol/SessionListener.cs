using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace LoupixDeck.Plugin.LPlugBridge.Protocol;

/// <summary>
/// A WebSocket server on a free loopback port for one plugin process. The plugin connects as
/// the client, the way Loupedeck's own service is reached; its session token is checked by
/// <see cref="PluginLink"/>.
/// </summary>
public sealed class SessionListener : IDisposable
{
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    private readonly TcpListener _listener;

    private SessionListener(TcpListener listener, string url)
    {
        _listener = listener;
        Url = url;
    }

    public string Url { get; }

    public static SessionListener Start()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        return new SessionListener(listener, "ws://127.0.0.1:" + port + "/");
    }

    /// <summary>Waits for the plugin to connect and completes the WebSocket handshake.</summary>
    public async Task<WebSocket> AcceptAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        TcpClient client = await _listener.AcceptTcpClientAsync(limit.Token);
        try
        {
            NetworkStream stream = client.GetStream();
            string headers = await ReadHeadersAsync(stream, limit.Token);
            string key = Header(headers, "Sec-WebSocket-Key");
            if (key.Length == 0)
                throw new IOException("the plugin did not open a WebSocket");

            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
            byte[] response = Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
            await stream.WriteAsync(response, limit.Token);
            return WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null,
                keepAliveInterval: TimeSpan.FromSeconds(30));
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void Dispose() => _listener.Stop();

    private static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        List<byte> data = new(256);
        byte[] one = new byte[1];
        while (data.Count < 8192)
        {
            if (await stream.ReadAsync(one, cancellationToken) == 0)
                break;

            data.Add(one[0]);
            if (data.Count >= 4 && data[^4] == '\r' && data[^3] == '\n' && data[^2] == '\r' && data[^1] == '\n')
                return Encoding.ASCII.GetString(data.ToArray());
        }

        throw new IOException("the plugin handshake did not finish");
    }

    private static string Header(string headers, string name)
    {
        foreach (string line in headers.Split("\r\n"))
        {
            int split = line.IndexOf(':');
            if (split > 0 && line[..split].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                return line[(split + 1)..].Trim();
        }

        return "";
    }
}
