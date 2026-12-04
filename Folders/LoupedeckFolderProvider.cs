using System.Runtime.CompilerServices;
using LoupixDeck.Plugin.LPlugBridge.Commands;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Folders;

/// <summary>
/// Shows a Loupedeck plugin folder (<c>PluginDynamicFolder</c>) on the touch screen: its keys in
/// reading order, its dial actions on the rotaries. When the folder has more keys than fit, the
/// last two slots page through them.
/// </summary>
internal sealed class LoupedeckFolderProvider : FolderProviderBase
{
    private const string NavigateUp = "__folder_up__";
    private const string NavigateLeft = "__folder_left__";
    private const string NavigateRight = "__folder_right__";

    private readonly PluginSession _session;
    private readonly string _folder;
    private readonly string _title;
    private readonly IPluginHost _host;
    private readonly IPluginLogger _logger;
    private readonly Action<LoupedeckFolderProvider> _closed;
    private volatile FolderLayoutInfo _layout = new();
    private int _page;

    public LoupedeckFolderProvider(PluginSession session, string folder, string title, IPluginHost host,
        IPluginLogger logger, Action<LoupedeckFolderProvider> closed)
    {
        _session = session;
        _folder = folder;
        _title = title;
        _host = host;
        _logger = logger;
        _closed = closed;
    }

    public override string Title => _title;

    public string PackageName => _session.Package.Name;

    public string FolderName => _folder;

    public override void OnEnter()
    {
        _page = 0;
        _ = LoadAsync("OpenFolder");
    }

    public override void OnExit()
    {
        _closed(this);
        PluginLink? link = _session.Link;
        if (link != null)
            _ = link.FolderAsync("CloseFolder", _folder).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>The plugin says the folder's content changed.</summary>
    public void Reload() => _ = LoadAsync("GetFolder");

    /// <summary>One of the folder's actions has a new text or image.</summary>
    public void Repaint(string actionName)
    {
        FolderLayoutInfo layout = _layout;
        if (layout.Buttons.Contains(actionName) || layout.Rotate.Contains(actionName) || layout.Press.Contains(actionName))
            RaiseEntriesChanged();
    }

    public override IReadOnlyList<FolderEntry> BuildEntries()
    {
        FolderGridInfo grid = _host.FolderGrid;
        List<string> buttons = _layout.Buttons
            .Where(name => name is not (NavigateUp or NavigateLeft or NavigateRight))
            .ToList();

        int capacity = grid.TotalSlots - 1;
        bool paged = buttons.Count > capacity;
        int perPage = paged ? Math.Max(1, capacity - 2) : capacity;
        int pages = Math.Max(1, (buttons.Count + perPage - 1) / perPage);
        _page = Math.Clamp(_page, 0, pages - 1);

        List<FolderEntry> entries = [];
        int index = 0;
        foreach (string name in buttons.Skip(_page * perPage).Take(perPage))
        {
            int slot = grid.SlotForIndex(index++);
            if (slot < 0)
                break;

            if (string.IsNullOrEmpty(name))
                continue;

            string action = name;
            byte[]? image = _session.GetImage(action);
            // A package icon is drawn with its label by the tile; a host before 1.28 has no Render.
            bool tile = image == null && HostRendersEntries && _session.GetPackageIcon(action) != null;
            entries.Add(tile
                ? TileEntry(slot, action)
                : new FolderEntry
                {
                    SlotIndex = slot,
                    Text = image == null ? ActionTile.Text(_session, action) : "",
                    Image = image,
                    TextSize = 13,
                    OnPress = () => RunAsync(action),
                });
        }

        if (paged)
        {
            AddPager(entries, grid, capacity - 2, "‹", () => Turn(-1));
            AddPager(entries, grid, capacity - 1, "›", () => Turn(1));
        }

        return entries;
    }

    private static bool HostRendersEntries => SdkInfo.Version >= new Version(1, 28);

    /// <summary>An entry the tile draws itself. Kept apart: <see cref="FolderEntry.Render"/> needs SDK 1.28.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private FolderEntry TileEntry(int slot, string action) => new()
    {
        SlotIndex = slot,
        Render = canvas => ActionTile.Draw(_session, action, canvas),
        OnPress = () => RunAsync(action),
    };

    public override IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides
    {
        get
        {
            FolderLayoutInfo layout = _layout;
            Dictionary<int, RotaryOverride> overrides = [];
            for (int i = 0; i < layout.Rotate.Count; i++)
            {
                string rotate = layout.Rotate[i];
                string press = i < layout.Press.Count ? layout.Press[i] : "";
                if (string.IsNullOrEmpty(rotate) && string.IsNullOrEmpty(press))
                    continue;

                overrides[i] = new RotaryOverride
                {
                    OnLeft = string.IsNullOrEmpty(rotate) ? null : () => AdjustAsync(rotate, -1),
                    OnRight = string.IsNullOrEmpty(rotate) ? null : () => AdjustAsync(rotate, 1),
                    OnPress = string.IsNullOrEmpty(press) ? null : () => RunAsync(press),
                    Label = string.IsNullOrEmpty(rotate) ? null : FirstLine(ActionTile.Text(_session, rotate)),
                };
            }

            return overrides;
        }
    }

    private static void AddPager(List<FolderEntry> entries, FolderGridInfo grid, int index, string text, Func<Task> press)
    {
        int slot = grid.SlotForIndex(index);
        if (slot >= 0)
            entries.Add(new FolderEntry { SlotIndex = slot, Text = text, TextSize = 28, Bold = true, OnPress = press });
    }

    private Task Turn(int delta)
    {
        _page += delta;
        RaiseEntriesChanged();
        return Task.CompletedTask;
    }

    private async Task LoadAsync(string request)
    {
        try
        {
            PluginLink? link = _session.Link;
            FolderLayoutInfo? layout = link == null ? null : await link.FolderAsync(request, _folder);
            if (layout != null)
            {
                _layout = layout;
                RaiseEntriesChanged();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"{_session.Package.Name}: folder {_folder}: {ex.Message}");
        }
    }

    private async Task RunAsync(string action)
    {
        string? error = await _session.ExecuteAsync(action);
        if (error != null)
            _logger.Warn($"{_session.Package.Name}: {action}: {error}");
    }

    private async Task AdjustAsync(string action, int clicks)
    {
        string? error = await _session.AdjustAsync(action, clicks);
        if (error != null)
            _logger.Warn($"{_session.Package.Name}: {action}: {error}");
    }

    private static string FirstLine(string text)
    {
        int lineBreak = text.IndexOf('\n');
        return lineBreak >= 0 ? text[..lineBreak] : text;
    }
}
