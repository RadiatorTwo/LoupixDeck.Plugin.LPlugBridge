using LoupixDeck.Plugin.LPlugBridge.Commands;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge;

/// <summary>
/// The command menu: one branch per running Loupedeck plugin, its actions grouped the way the
/// plugin groups them. Built from cached action lists, so it never waits for a plugin.
/// </summary>
public sealed partial class LPlugBridgePlugin : IMenuContributor
{
    public Task<IReadOnlyList<MenuNode>> GetMenuNodes(ButtonTargets target)
    {
        List<MenuNode> nodes = [];
        BridgeService? bridge = _bridge;
        if (bridge == null)
            return Task.FromResult<IReadOnlyList<MenuNode>>(nodes);

        bool rotary = target.HasFlag(ButtonTargets.RotaryEncoder);
        foreach (PluginSession session in bridge.Sessions)
        {
            List<(string Group, MenuNode Leaf)> leaves = [];
            foreach (ActionInfo action in session.Actions)
            {
                MenuNode? leaf = Leaf(session, action, rotary);
                if (leaf != null)
                    leaves.Add((action.Group, leaf));
            }

            if (leaves.Count == 0)
                continue;

            nodes.Add(new MenuNode { Name = session.Package.DisplayName, Children = Grouped(leaves) });
        }

        return Task.FromResult<IReadOnlyList<MenuNode>>(nodes);
    }

    private static MenuNode? Leaf(PluginSession session, ActionInfo action, bool rotary)
    {
        string plugin = session.Package.Name;
        if (action.IsFolder)
        {
            return new MenuNode
            {
                Name = action.DisplayName,
                CommandName = OpenFolderCommand.Name,
                Parameters = ActionRef.Parameters(plugin, action.Name),
            };
        }

        if (action.Adjustment)
        {
            if (!rotary)
                return null;

            return new MenuNode
            {
                Name = action.DisplayName,
                CommandName = AdjustActionCommand.Name,
                Parameters = ActionRef.Parameters(plugin, action.Name),
            };
        }

        // A profile action asks for one value when it is bound: each value is a leaf of its own.
        if (action.EditorKind == "profile")
        {
            if (!session.ProfileItems.TryGetValue(action.Name, out IReadOnlyList<Choice>? items) || items.Count == 0)
                return null;

            return new MenuNode
            {
                Name = action.DisplayName,
                Children = items.Select(item => new MenuNode
                {
                    Name = item.Label,
                    CommandName = RunActionCommand.Name,
                    Parameters = ActionRef.Parameters(plugin, action.Name + "|" + item.Value),
                }).ToList(),
            };
        }

        // An action editor action needs its form filled in; the SDK has no form for that yet.
        if (action.EditorKind == "editor")
            return null;

        return new MenuNode
        {
            Name = action.DisplayName,
            CommandName = RunActionCommand.Name,
            Parameters = ActionRef.Parameters(plugin, action.Name),
        };
    }

    /// <summary>Puts leaves under their plugin group; actions without a group stay at the top.</summary>
    private static List<MenuNode> Grouped(List<(string Group, MenuNode Leaf)> leaves)
    {
        List<MenuNode> top = [];
        Dictionary<string, List<MenuNode>> groups = new(StringComparer.CurrentCultureIgnoreCase);
        foreach ((string group, MenuNode leaf) in leaves)
        {
            if (group.Length == 0)
            {
                top.Add(leaf);
                continue;
            }

            if (!groups.TryGetValue(group, out List<MenuNode>? members))
                groups[group] = members = [];
            members.Add(leaf);
        }

        // A single group adds a level without telling the user anything.
        if (top.Count == 0 && groups.Count == 1)
            return groups.Values.First();

        return
        [
            .. groups.OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new MenuNode { Name = g.Key, Children = g.Value }),
            .. top,
        ];
    }
}
