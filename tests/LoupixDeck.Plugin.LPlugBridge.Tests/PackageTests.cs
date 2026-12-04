using System.IO.Compression;
using LoupixDeck.Plugin.LPlugBridge.Hosting;
using LoupixDeck.Plugin.LPlugBridge.Packages;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

public class PackageTests
{
    [Fact]
    public void ParseKeepsFlatFieldsOnly()
    {
        Dictionary<string, string> fields = LoupedeckPackage.Parse("""
            name: Demo
            displayName: "Demo Plugin"
            version: 1.0 # released
            pluginRuntime: nodejs
            entryPoint: index.mjs
            supportedDevices:
              - LoupedeckCtFamily
            """);

        Assert.Equal("Demo", fields["name"]);
        Assert.Equal("Demo Plugin", fields["displayName"]);
        Assert.Equal("1.0", fields["version"]);
        Assert.Equal(PackageRuntime.NodeJs, LoupedeckPackage.RuntimeOf(fields));
        Assert.Equal("", fields["supportedDevices"]);
        Assert.False(fields.ContainsKey("LoupedeckCtFamily"));
        Assert.Equal("index.mjs", LoupedeckPackage.EntryOf(fields, new HashSet<string> { "index.mjs" }));
    }

    [Fact]
    public void TheEntryIsFoundInTheBinaryFolderForThisSystem()
    {
        Dictionary<string, string> fields = new()
        {
            ["pluginFileName"] = "WeatherPlugin.dll",
            ["pluginFolderWin"] = "./win/",
            ["pluginFolderMac"] = @".\mac\",
        };
        HashSet<string> names = ["win/WeatherPlugin.dll", "mac/WeatherPlugin.dll"];

        string expected = OperatingSystem.IsWindows() ? "win/WeatherPlugin.dll" : "mac/WeatherPlugin.dll";
        Assert.Equal(expected, LoupedeckPackage.EntryOf(fields, names));
    }

    [Theory]
    [InlineData("./bin\\win/", "bin/win")]
    [InlineData("../../etc", "etc")]
    [InlineData(".", "")]
    public void NormalizeNeverLeavesThePackage(string path, string expected) =>
        Assert.Equal(expected, LoupedeckPackage.Normalize(path));

    [Fact]
    public void InstallRejectsAPathThatEscapesTheFolder()
    {
        string root = TestFiles.NewRoot();
        string package = Path.Combine(root, "bad.lplug4");
        using (ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            TestFiles.Write(archive, "metadata/LoupedeckPackage.yaml", "name: Bad\npluginRuntime: nodejs\nentryPoint: index.mjs\n");
            TestFiles.Write(archive, "index.mjs", "export {}\n");
            TestFiles.Write(archive, "../outside.txt", "nope");
        }

        InstallResult result = PackageInstaller.Install(package, Path.Combine(root, "packages"), new HostLayout(Path.Combine(root, "host")));

        Assert.False(result.Ok);
        Assert.False(File.Exists(Path.Combine(root, "outside.txt")));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "packages")));
    }

    [Fact]
    public void InstallUnpacksANodePluginAndReadsItBack()
    {
        string root = TestFiles.NewRoot();
        string packages = Path.Combine(root, "packages");

        InstallResult result = PackageInstaller.Install(TestFiles.NodePackage(root), packages, new HostLayout(Path.Combine(root, "host")));

        Assert.True(result.Ok, result.Error);
        Assert.Equal("Demo", result.Name);
        Assert.Equal(PackageRuntime.NodeJs, result.Runtime);
        PackageInfo? installed = LoupedeckPackage.ReadInstalled(Path.Combine(packages, "Demo"));
        Assert.NotNull(installed);
        Assert.Equal("index.mjs", installed.Entry);
        Assert.True(PackageInstaller.Uninstall(packages, "Demo"));
        Assert.False(Directory.Exists(Path.Combine(packages, "Demo")));
    }

    [Fact]
    public void AFrameworkPluginUsesTheMonoStandIns()
    {
        string root = TestFiles.NewRoot();
        string dll = Path.Combine(root, "Plugin.dll");
        File.WriteAllBytes(dll, System.Text.Encoding.ASCII.GetBytes("prefix .NETFramework,Version=v4.7.2 suffix"));
        HostLayout host = new(Path.Combine(root, "host"));
        Directory.CreateDirectory(host.MonoDirectory);
        File.WriteAllBytes(Path.Combine(host.MonoDirectory, "WindowsInput.dll"), [1]);

        Assert.True(HostLayout.IsFramework(dll));
        Assert.Equal(host.MonoDirectory, host.StandInDirectory(dll));
    }

    [Theory]
    [InlineData("ctrl+shift+m", "ctrl+shift+m")]
    [InlineData("ctrl+bracketleft", "ctrl+leftbracket")]
    [InlineData("ctrl++", "ctrl++")]
    [InlineData("nextsong", "nexttrack")]
    public void HostKeyNamesBecomeLoupixDeckKeyNames(string combination, string expected) =>
        Assert.Equal(expected, KeyNameMap.Combination(combination));
}
