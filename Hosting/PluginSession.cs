using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LoupixDeck.Plugin.LPlugBridge.Packages;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

public enum SessionState
{
    Stopped,
    Starting,
    Running,
    Failed
}

/// <summary>
/// Runs one installed Loupedeck plugin: starts its process, accepts its connection, keeps its
/// action list, texts and images, and restarts it when it ends. Every member is safe to call
/// from any thread; the getters only read caches and never wait for the plugin.
/// </summary>
public sealed class PluginSession : IAsyncDisposable
{
    private const int MaxQuickRestarts = 3;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan StableRun = TimeSpan.FromSeconds(60);

    private readonly string _directory;
    private readonly HostLayout _host;
    private readonly ProcessTracker _tracker;
    private readonly IPluginLogger _logger;
    private readonly Func<IPluginInput?> _input;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _images = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _fetching = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _packageIcons = new(StringComparer.Ordinal);
    private Task _run = Task.CompletedTask;
    private volatile PluginLink? _link;
    private volatile IReadOnlyList<ActionInfo> _actions = [];
    private volatile PluginStatusInfo? _status;
    private volatile IReadOnlyDictionary<string, IReadOnlyList<Choice>> _profileItems =
        new Dictionary<string, IReadOnlyList<Choice>>();
    private volatile IReadOnlyList<PreferenceInfo> _preferences = [];

    public PluginSession(PackageInfo package, string directory, HostLayout host, ProcessTracker tracker,
        IPluginLogger logger, Func<IPluginInput?> input)
    {
        Package = package;
        _directory = directory;
        _host = host;
        _tracker = tracker;
        _logger = logger;
        _input = input;
    }

    public PackageInfo Package { get; }

    /// <summary>The file that starts the plugin: its DLL, or its Node entry script.</summary>
    public string EntryFile => Path.Combine(_directory, Package.Entry.Replace('/', Path.DirectorySeparatorChar));

    public SessionState State { get; private set; } = SessionState.Stopped;

    /// <summary>Why the session failed, or empty.</summary>
    public string Problem { get; private set; } = "";

    public IReadOnlyList<ActionInfo> Actions => _actions;

    /// <summary>The values each profile action offers (for example the cities of a weather plugin), by action name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> ProfileItems => _profileItems;

    /// <summary>
    /// The values each action editor action starts with, as the plugin fills in its form
    /// unopened: list selections and control defaults. Used while a binding has no values yet.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> EditorDefaults => _editorDefaults;

    private volatile IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _editorDefaults =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>The plugin's preferences (accounts), as last read.</summary>
    public IReadOnlyList<PreferenceInfo> Preferences => _preferences;

    /// <summary>The plugin's own report about itself, or null when it never sent one.</summary>
    public PluginStatusInfo? Status => _status;

    /// <summary>The live connection, or null while the plugin is not connected.</summary>
    public PluginLink? Link => _link;

    /// <summary>The state, the action list, the status or the preferences changed.</summary>
    public event Action<PluginSession>? Changed;

    /// <summary>The text or image of an action changed; the argument is the action name.</summary>
    public event Action<PluginSession, string>? ActionChanged;

    /// <summary>A folder of the plugin changed (<c>FolderChanged</c>) or asked to close (<c>FolderClose</c>).</summary>
    public event Action<PluginSession, string, string>? FolderEvent;

    public void Start()
    {
        if (!_run.IsCompleted)
            return;

        _run = Task.Run(RunAsync);
    }

    /// <summary>The cached text of an action. Fetches it in the background when it is not known yet.</summary>
    public string? GetText(string actionName)
    {
        if (_texts.TryGetValue(actionName, out string? text))
            return text;

        Fetch(actionName);
        return null;
    }

    /// <summary>The cached image of an action. Fetches it in the background when it is not known yet.</summary>
    public byte[]? GetImage(string actionName)
    {
        if (_images.TryGetValue(actionName, out byte[]? image))
            return image;

        Fetch(actionName);
        return null;
    }

    /// <summary>The icon the package ships for an action, or null. Read once, then kept.</summary>
    public byte[]? GetPackageIcon(string actionName) =>
        _packageIcons.GetOrAdd(actionName, name => PackageIcon.Read(_directory, name));

    /// <summary>Drops the cached text and image of an action and fetches them again.</summary>
    public void Refresh(string actionName)
    {
        _texts.TryRemove(actionName, out _);
        _images.TryRemove(actionName, out _);
        Fetch(actionName);
    }

    public async Task<string?> ExecuteAsync(string actionName)
    {
        PluginLink? link = _link;
        if (link == null)
            return "not connected";

        string? error = await link.ExecuteCommandAsync(actionName);
        Refresh(actionName);
        return error;
    }

    /// <summary>
    /// The form of an action editor action for <paramref name="values"/>. With
    /// <paramref name="changedControl"/> set, tells the plugin the user changed that control first.
    /// Null when the plugin is not connected or does not answer.
    /// </summary>
    public Task<EditorState?> GetEditorAsync(string actionName, IReadOnlyDictionary<string, string> values,
        string? changedControl = null)
    {
        PluginLink? link = _link;
        if (link == null)
            return Task.FromResult<EditorState?>(null);

        return changedControl == null
            ? link.GetEditorAsync(actionName, values)
            : link.EditorValueChangedAsync(actionName, changedControl, values);
    }

    public async Task<string?> AdjustAsync(string actionName, int clicks)
    {
        PluginLink? link = _link;
        if (link == null)
            return "not connected";

        string? error = await link.ExecuteAdjustmentAsync(actionName, clicks);
        Refresh(actionName);
        return error;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_stopping.IsCancellationRequested)
            await _stopping.CancelAsync();

        try
        {
            await _run.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
        }

        SetState(SessionState.Stopped, "");
    }

    private async Task RunAsync()
    {
        int quickFailures = 0;
        while (!_stopping.IsCancellationRequested)
        {
            Stopwatch running = Stopwatch.StartNew();
            string problem = await RunOnceAsync();
            if (_stopping.IsCancellationRequested)
                break;

            quickFailures = running.Elapsed >= StableRun ? 1 : quickFailures + 1;
            if (quickFailures > MaxQuickRestarts)
            {
                SetState(SessionState.Failed, problem);
                _logger.Warn($"{Package.Name}: gave up after {MaxQuickRestarts} restarts: {problem}");
                return;
            }

            _logger.Info($"{Package.Name}: {problem}; restarting");
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * quickFailures), _stopping.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One life of the plugin process. Returns why it ended.</summary>
    private async Task<string> RunOnceAsync()
    {
        LaunchCommand? command = _host.Decide(Package.Runtime, EntryFile);
        if (command == null)
        {
            string missing = Package.Runtime == PackageRuntime.NodeJs ? "Node.js is not installed" : "no plugin host is available";
            SetState(SessionState.Failed, missing);
            return missing;
        }

        SetState(SessionState.Starting, "");
        using SessionListener listener = SessionListener.Start();
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        using Process? process = StartProcess(command, listener.Url, token);
        if (process == null)
            return "the plugin process did not start";

        _tracker.Add(process);
        try
        {
            using CancellationTokenSource exited = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
            Task waitForExit = process.WaitForExitAsync(_stopping.Token).ContinueWith(_ =>
            {
                try
                {
                    exited.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }, TaskScheduler.Default);

            PluginLink link;
            try
            {
                System.Net.WebSockets.WebSocket socket = await listener.AcceptAsync(ConnectTimeout, exited.Token);
                link = await PluginLink.AcceptAsync(socket, token, Package.Name, ConnectTimeout, exited.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException
                                           or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException)
            {
                return process.HasExited ? $"the plugin ended with code {process.ExitCode}" : "the plugin did not connect";
            }

            await using (link)
            {
                TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                link.Closed += () => closed.TrySetResult();
                link.EventReceived += (name, parameters) => OnEvent(link, name, parameters);
                _link = link;
                await LoadActionsAsync(link);
                await LoadPreferencesAsync(link);
                SetState(SessionState.Running, "");

                await Task.WhenAny(closed.Task, waitForExit, Task.Delay(Timeout.Infinite, _stopping.Token));
                _link = null;
                if (_stopping.IsCancellationRequested)
                    await link.StopAsync();
            }

            return process.HasExited ? $"the plugin ended with code {process.ExitCode}" : "the plugin closed the connection";
        }
        finally
        {
            _link = null;
            End(process);
            _tracker.Remove(process.Id);
            _texts.Clear();
            _images.Clear();
        }
    }

    private Process? StartProcess(LaunchCommand command, string url, string token)
    {
        ProcessStartInfo info = new(command.FileName)
        {
            WorkingDirectory = _directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in command.Arguments)
            info.ArgumentList.Add(argument);

        string data = Path.Combine(_directory, ".data");
        Directory.CreateDirectory(data);
        info.Environment["LPS_SERVER_URL"] = url;
        info.Environment["LPS_SESSION_TOKEN"] = token;
        info.Environment["LPS_PLUGIN_NAME"] = Package.Name;
        info.Environment["LPS_PLUGIN_PACKAGE_DIRECTORY_PATH"] = _directory;
        info.Environment["LPS_PLUGIN_DATA_DIRECTORY"] = data;
        info.Environment["LPS_PARENT_PID"] = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (command.Mono)
            info.Environment["MONO_REGISTRY_PATH"] = Path.Combine(data, "mono-registry");

        try
        {
            Process? process = Process.Start(info);
            if (process == null)
                return null;

            process.OutputDataReceived += (_, e) => Log(e.Data);
            process.ErrorDataReceived += (_, e) => Log(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger.Error($"{Package.Name}: could not start {command.FileName}", ex);
            return null;
        }
    }

    private void Log(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
            _logger.Info($"[{Package.Name}] {line}");
    }

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited && !process.WaitForExit(TimeSpan.FromSeconds(2)))
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or NotSupportedException)
        {
        }
    }

    private async Task LoadActionsAsync(PluginLink link)
    {
        try
        {
            IReadOnlyList<ActionInfo> actions = await link.GetActionListAsync();
            Dictionary<string, IReadOnlyList<Choice>> items = new(StringComparer.Ordinal);
            foreach (ActionInfo action in actions.Where(a => a.EditorKind == "profile"))
            {
                EditorState? state = await link.GetEditorAsync(action.Name, new Dictionary<string, string>());
                if (state != null)
                    items[action.Name] = state.Items;
            }

            Dictionary<string, IReadOnlyDictionary<string, string>> defaults = new(StringComparer.Ordinal);
            foreach (ActionInfo action in actions.Where(a => a.EditorKind == "editor"))
            {
                EditorState? state = await link.GetEditorAsync(action.Name, new Dictionary<string, string>());
                if (state != null)
                    defaults[action.Name] = EditorValues.Defaults(action, state);
            }

            _actions = actions;
            _profileItems = items;
            _editorDefaults = defaults;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException
                                       or System.Net.WebSockets.WebSocketException)
        {
            _logger.Warn($"{Package.Name}: no action list: {ex.Message}");
        }
    }

    private async Task LoadPreferencesAsync(PluginLink link)
    {
        // Preferences are a request of the bridge's own .NET host. Logitech's
        // Node.js SDK does not know it and would only log an unknown request.
        if (Package.Runtime == PackageRuntime.NodeJs)
        {
            _preferences = [];
            return;
        }

        try
        {
            _preferences = await link.GetPreferencesAsync();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException
                                       or System.Net.WebSockets.WebSocketException)
        {
            _preferences = [];
        }
    }

    private void Fetch(string actionName)
    {
        PluginLink? link = _link;
        if (link == null || !_fetching.TryAdd(actionName, 0))
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                string? text = await link.GetActionTextAsync(actionName);
                byte[]? image = await link.GetActionImageAsync(actionName);
                _texts[actionName] = text ?? "";
                _images[actionName] = image;
                ActionChanged?.Invoke(this, actionName);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException
                                           or System.Net.WebSockets.WebSocketException or ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                _logger.Warn($"{Package.Name}: {actionName} could not be drawn: {ex.Message}");
            }
            finally
            {
                _fetching.TryRemove(actionName, out _);
            }
        });
    }

    private void OnEvent(PluginLink link, string name, JsonObject parameters)
    {
        switch (name)
        {
            case "SendKeyboardShortcut":
                Input(input => input.SendKeyCombination(KeyNameMap.Combination(Text(parameters, "combo"))));
                break;
            case "SendText":
                Input(input => input.SendText(Text(parameters, "text")));
                break;
            case "KeyState":
                string key = KeyNameMap.Key(Text(parameters, "key"));
                bool down = PluginLink.Str(parameters["down"]) == "true";
                Input(input => down ? input.KeyDown(key) : input.KeyUp(key));
                break;
            case "Scroll":
                int.TryParse(PluginLink.Str(parameters["clicks"]), out int clicks);
                bool horizontal = PluginLink.Str(parameters["horizontal"]) == "true";
                Input(input => input.Scroll(clicks, horizontal));
                break;
            case "ActionListChanged":
                _ = Task.Run(async () =>
                {
                    await LoadActionsAsync(link);
                    Changed?.Invoke(this);
                });
                break;
            case "ActionTextChanged":
                // Node plugins push the new text with the event.
                string textAction = Text(parameters, "actionName");
                if (textAction.Length > 0)
                {
                    _texts[textAction] = Text(parameters, "text");
                    ActionChanged?.Invoke(this, textAction);
                }

                break;
            case "ActionImageChanged":
                string imageAction = Text(parameters, "actionName");
                if (imageAction.Length > 0)
                {
                    Refresh(imageAction);
                    // An action without a parameter in the event changed for every set of values it
                    // is bound with ("Name|value", "Name|{form}").
                    if (!imageAction.Contains('|'))
                    {
                        string prefix = imageAction + "|";
                        foreach (string bound in _texts.Keys.Concat(_images.Keys).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Distinct().ToList())
                            Refresh(bound);
                    }
                }

                break;
            case "PluginStatusChanged":
                _status = new PluginStatusInfo
                {
                    Status = Text(parameters, "status"),
                    Message = Text(parameters, "message"),
                    SupportUrl = Text(parameters, "supportUrl"),
                    SupportUrlTitle = Text(parameters, "supportUrlTitle"),
                };
                Changed?.Invoke(this);
                break;
            case "PreferencesChanged":
                _ = Task.Run(async () =>
                {
                    await LoadPreferencesAsync(link);
                    Changed?.Invoke(this);
                });
                break;
            case "FolderChanged":
            case "FolderClose":
                FolderEvent?.Invoke(this, name, Text(parameters, "folder"));
                break;
        }
    }

    private void Input(Func<IPluginInput, bool> send)
    {
        try
        {
            IPluginInput? input = _input();
            if (input == null || !send(input))
                _logger.Warn($"{Package.Name}: keyboard or mouse input is not available");
        }
        catch (MissingMethodException)
        {
            _logger.Warn($"{Package.Name}: this LoupixDeck is too old to send keyboard input for plugins");
        }
    }

    private void SetState(SessionState state, string problem)
    {
        if (State == state && Problem == problem)
            return;

        State = state;
        Problem = problem;
        Changed?.Invoke(this);
    }

    private static string Text(JsonObject parameters, string key) => PluginLink.Str(parameters[key]) ?? "";
}
