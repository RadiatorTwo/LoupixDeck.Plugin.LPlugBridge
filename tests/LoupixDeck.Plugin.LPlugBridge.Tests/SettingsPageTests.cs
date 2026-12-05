using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Protocol;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

public class SettingsPageTests
{
    [Fact]
    public void FilePickerFrom139()
    {
        Assert.True(LPlugBridgePlugin.HostHasFilePicker(new Version(1, 39, 0)));
        Assert.True(LPlugBridgePlugin.HostHasFilePicker(new Version(1, 40, 0)));
        Assert.False(LPlugBridgePlugin.HostHasFilePicker(new Version(1, 38, 0)));
    }

    public static TheoryData<SessionState, string?, string?, PluginSettingStatus> Statuses => new()
    {
        { SessionState.Failed, null, null, PluginSettingStatus.Error },
        { SessionState.Starting, null, null, PluginSettingStatus.Warning },
        { SessionState.Running, null, null, PluginSettingStatus.Ok },
        { SessionState.Running, "Warning", "Not logged in", PluginSettingStatus.Warning },
        { SessionState.Running, "Normal", "x", PluginSettingStatus.Ok },
        { SessionState.Running, "Error", "", PluginSettingStatus.Warning },
        { SessionState.Running, "", "", PluginSettingStatus.Ok },
        { SessionState.Stopped, null, null, PluginSettingStatus.None },
    };

    [Theory]
    [MemberData(nameof(Statuses))]
    public void StatusOf(SessionState state, string? status, string? message, PluginSettingStatus expected)
    {
        PluginStatusInfo? info = status == null ? null : new PluginStatusInfo { Status = status, Message = message ?? "" };

        Assert.Equal(expected, LPlugBridgePlugin.StatusOf(state, info));
    }
}
