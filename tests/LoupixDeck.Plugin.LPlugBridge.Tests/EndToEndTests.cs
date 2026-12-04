using System.Collections.Concurrent;
using System.Diagnostics;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Packages;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

/// <summary>
/// Installs the sample Loupedeck plugin, runs it in the real plugin host and drives it through
/// the bridge: actions, texts, images, dials and the keyboard path.
/// </summary>
public class EndToEndTests
{
    private const string Greet = "Loupedeck.SamplePlugin.GreetCommand";
    private const string Shortcut = "Loupedeck.SamplePlugin.ShortcutCommand";
    private const string Counter = "Loupedeck.SamplePlugin.CounterAdjustment";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task AnInstalledPluginRunsInTheHost()
    {
        string root = TestFiles.NewRoot();
        string pluginFolder = TestFiles.PluginFolderWithHost(root);
        RecordingInput input = new();
        TestLogger logger = new();
        await using BridgeService bridge = new(pluginFolder, logger, () => input);

        InstallResult result = await bridge.InstallAsync(TestFiles.SamplePackage(root));

        Assert.True(result.Ok, result.Error);
        Assert.Equal(Path.Combine(root, "lplugbridge", "packages"), bridge.PackagesRoot);
        PluginSession session = Assert.Single(bridge.Sessions);
        await Until(() => session.State == SessionState.Running, () => logger.Dump() + session.Problem);

        Assert.Contains(session.Actions, a => a.Name == Greet && !a.Adjustment);
        ActionInfo counter = Assert.Single(session.Actions, a => a.Name == Counter);
        Assert.True(counter.Adjustment);
        Assert.True(counter.HasReset);

        // Text and image are fetched in the background on first use.
        session.GetText(Greet);
        await Until(() => session.GetText(Greet) == "Greet 0", logger.Dump);
        await Until(() => session.GetImage(Greet) is { Length: > 8 }, logger.Dump);
        byte[] png = session.GetImage(Greet)!;
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);

        Assert.Null(await session.ExecuteAsync(Greet));
        await Until(() => session.GetText(Greet) == "Greet 1", logger.Dump);

        Assert.Null(await session.AdjustAsync(Counter, 3));
        await Until(() => session.GetText(Counter)?.EndsWith("3", StringComparison.Ordinal) == true, logger.Dump);
        Assert.Null(await session.ExecuteAsync(counter.ResetName));
        session.Refresh(Counter);
        await Until(() => session.GetText(Counter)?.EndsWith("0", StringComparison.Ordinal) == true, logger.Dump);

        Assert.Null(await session.ExecuteAsync(Shortcut));
        await Until(() => input.Combinations.Contains("ctrl+shift+m"), () => string.Join(", ", input.Combinations));
    }

    [Fact]
    public async Task StoppingTheBridgeEndsThePluginProcess()
    {
        string root = TestFiles.NewRoot();
        string pluginFolder = TestFiles.PluginFolderWithHost(root);
        TestLogger logger = new();
        BridgeService bridge = new(pluginFolder, logger, () => null);
        await bridge.InstallAsync(TestFiles.SamplePackage(root));
        PluginSession session = Assert.Single(bridge.Sessions);
        await Until(() => session.State == SessionState.Running, logger.Dump);
        string tracked = File.ReadAllText(Path.Combine(bridge.DataRoot, "processes.txt"));
        int pid = int.Parse(tracked.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);

        await bridge.DisposeAsync();

        await Until(() => !Running(pid), () => "process " + pid + " still runs");
        Assert.Equal("", File.ReadAllText(Path.Combine(bridge.DataRoot, "processes.txt")).Trim());
    }

    private static bool Running(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task Until(Func<bool> condition, Func<string> explain)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > Timeout)
                Assert.Fail("timed out: " + explain());
            await Task.Delay(50);
        }
    }

    private sealed class RecordingInput : IPluginInput
    {
        public ConcurrentBag<string> Combinations { get; } = [];

        public bool SendKeyCombination(string combination)
        {
            Combinations.Add(combination);
            return true;
        }

        public bool SendText(string text) => true;

        public bool KeyDown(string key) => true;

        public bool KeyUp(string key) => true;

        public bool Scroll(int clicks, bool horizontal = false) => true;
    }

    private sealed class TestLogger : IPluginLogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public void Info(string message) => _lines.Enqueue("info  " + message);

        public void Warn(string message) => _lines.Enqueue("warn  " + message);

        public void Error(string message, Exception? exception = null) => _lines.Enqueue("error " + message + " " + exception);

        public string Dump() => string.Join(Environment.NewLine, _lines);
    }
}
