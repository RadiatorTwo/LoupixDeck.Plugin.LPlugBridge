using System.Collections.Concurrent;
using System.Diagnostics;
using LoupixDeck.Plugin.LPlugBridge.Commands;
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
    private const string Say = "Loupedeck.SamplePlugin.SayCommand";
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

        // The package's own icon for an action the plugin draws no image for.
        Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(session.GetPackageIcon(Shortcut)!));
        Assert.Null(session.GetPackageIcon(Greet));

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
    public async Task AnActionEditorActionIsAFormOfTheBridgeCommand()
    {
        string root = TestFiles.NewRoot();
        string pluginFolder = TestFiles.PluginFolderWithHost(root);
        TestLogger logger = new();
        await using BridgeService bridge = new(pluginFolder, logger, () => new RecordingInput());
        Assert.True((await bridge.InstallAsync(TestFiles.SamplePackage(root))).Ok);
        PluginSession session = Assert.Single(bridge.Sessions);
        await Until(() => session.State == SessionState.Running, () => logger.Dump() + session.Problem);
        string plugin = session.Package.Name;

        // Opening the form: the list has the plugin's items and takes the item it selects.
        ParameterForm form = (await ActionForm.GetAsync(bridge, Request(plugin, Say, []), null))!;
        Assert.Equal(["mood", "loud", "words"], form.Fields.Select(f => f.Name));
        FormField mood = form.Fields[0];
        Assert.Equal(FormFieldKind.Choice, mood.Kind);
        Assert.Equal(["happy", "angry"], mood.Choices.Select(c => c.Value));
        Assert.Equal("happy", mood.Value);
        Assert.Equal(FormFieldKind.Check, form.Fields[1].Kind);
        Assert.Equal("false", form.Fields[1].Value);
        Assert.Equal("hello", form.Fields[2].Placeholder);

        // A change the plugin answers: it ticks the checkbox and enables the text field.
        Dictionary<string, string> values = new() { ["mood"] = "angry" };
        form = (await ActionForm.GetAsync(bridge, Request(plugin, Say, values), "mood"))!;
        Assert.Equal("true", form.Fields[1].Value);
        Assert.True(form.Fields[2].Enabled);

        // A plain action has no form.
        Assert.Null(await ActionForm.GetAsync(bridge, Request(plugin, Greet, []), null));

        // A binding whose form was never opened runs with the values the form starts with.
        Assert.Equal("happy", session.EditorDefaults[Say]["mood"]);
        Assert.Equal("false", session.EditorDefaults[Say]["loud"]);

        // The bound values reach the plugin with the action.
        values = new() { ["mood"] = "angry", ["loud"] = "true", ["words"] = "go" };
        Assert.True(ActionRef.TryRead(["p", Say, ParameterFormValues.Format(values)], out _, out string bound));
        Assert.StartsWith(Say + "|{", bound);
        Assert.Null(await session.ExecuteAsync(bound));
        await Until(() => session.GetText(bound) == "angry! go", () => logger.Dump() + session.GetText(bound));
    }

    private static ParameterFormRequest Request(string plugin, string action, Dictionary<string, string> values) => new()
    {
        Parameters = [plugin, action, ParameterFormValues.Format(values)],
        ParameterName = "Values",
        Values = values,
    };

    [Fact]
    public async Task AFrameworkPluginRunsInTheFrameworkHostOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string root = TestFiles.NewRoot();
        string pluginFolder = TestFiles.PluginFolderWithHost(root);
        TestLogger logger = new();
        await using BridgeService bridge = new(pluginFolder, logger, () => null);

        InstallResult result = await bridge.InstallAsync(TestFiles.SamplePackage(root, framework: true));

        Assert.True(result.Ok, result.Error);
        PluginSession session = Assert.Single(bridge.Sessions);
        await Until(() => session.State == SessionState.Running, () => logger.Dump() + session.Problem);
        int pid = int.Parse(File.ReadAllText(Path.Combine(bridge.DataRoot, "processes.txt")).Split(' ')[0],
            System.Globalization.CultureInfo.InvariantCulture);
        using (Process host = Process.GetProcessById(pid))
            Assert.Equal(Path.Combine(pluginFolder, "host", "net48", "LoupedeckHost.exe"), host.MainModule!.FileName);
        Assert.Null(await session.ExecuteAsync(Greet));
        await Until(() => session.GetText(Greet) == "Greet 1", logger.Dump);
        await Until(() => session.GetImage(Greet) is { Length: > 8 }, logger.Dump);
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

    [Fact]
    public async Task TheHostEndsWhenItsParentIsGone()
    {
        string root = TestFiles.NewRoot();
        string package = Path.Combine(root, "pkg");
        System.IO.Compression.ZipFile.ExtractToDirectory(TestFiles.SamplePackage(root), package);
        using Process parent = StartStandInParent();
        using SessionListener listener = SessionListener.Start();

        ProcessStartInfo info = new("dotnet") { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(Path.Combine(TestFiles.HostBuild(), "LoupedeckHost.dll"));
        info.ArgumentList.Add(Path.Combine(package, "bin", "SamplePlugin.dll"));
        info.Environment["LPS_SERVER_URL"] = listener.Url;
        info.Environment["LPS_SESSION_TOKEN"] = "token";
        info.Environment["LPS_PLUGIN_NAME"] = "Sample";
        info.Environment["LPS_PLUGIN_DATA_DIRECTORY"] = Path.Combine(root, "data");
        info.Environment["LPS_PARENT_PID"] = parent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using Process host = Process.Start(info)!;
        try
        {
            using System.Net.WebSockets.WebSocket socket = await listener.AcceptAsync(Timeout, CancellationToken.None);
            await using PluginLink link = await PluginLink.AcceptAsync(socket, "token", "Sample", Timeout, CancellationToken.None);
            Assert.False(host.HasExited);

            parent.Kill();

            await Until(() => host.HasExited, () => "the host still runs after its parent ended");
        }
        finally
        {
            if (!host.HasExited)
                host.Kill(true);
        }
    }

    /// <summary>A process that only waits, standing in for LoupixDeck.</summary>
    private static Process StartStandInParent()
    {
        ProcessStartInfo info = OperatingSystem.IsWindows()
            ? new("ping", "-n 120 127.0.0.1")
            : new("sleep", "120");
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = true;
        return Process.Start(info)!;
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
