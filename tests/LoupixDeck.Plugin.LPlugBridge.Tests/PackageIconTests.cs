using LoupixDeck.Plugin.LPlugBridge.Packages;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

public class PackageIconTests
{
    private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\"/>";

    [Fact]
    public void AnActionFindsItsOwnIcon()
    {
        string root = TestFiles.NewRoot();
        string path = Icon(root, "actionicons", "QuestMaster.StartEncounter.svg");

        Assert.Equal(path, PackageIcon.Find(root, "QuestMaster.StartEncounter"));
        Assert.NotNull(PackageIcon.Read(root, "QuestMaster.StartEncounter"));
    }

    [Fact]
    public void AValueActionUsesItsValueIconThenTheClassIcon()
    {
        string root = TestFiles.NewRoot();
        string value = Icon(root, "actionicons", "Weather.WeatherCommand___Locations.svg");
        string type = Icon(root, "actionsymbols", "Weather.WeatherCommand.png");

        Assert.Equal(value, PackageIcon.Find(root, "Weather.WeatherCommand|Locations"));
        Assert.Equal(type, PackageIcon.Find(root, "Weather.WeatherCommand|Berlin"));
    }

    [Fact]
    public void AnActionEditorActionUsesItsNameOnly()
    {
        string root = TestFiles.NewRoot();
        string type = Icon(root, "actionicons", "Sample.Form.png");

        Assert.Equal(type, PackageIcon.Find(root, "Sample.Form|{\"name\":\"a/b\"}"));
    }

    [Fact]
    public void AnActionWithoutIconHasNone()
    {
        string root = TestFiles.NewRoot();
        Icon(root, "actionicons", "Other.svg");

        Assert.Null(PackageIcon.Find(root, "Missing"));
        Assert.Null(PackageIcon.Read(root, "Missing"));
        Assert.Null(PackageIcon.Find(root, "Missing|..\\Other"));
    }

    private static string Icon(string root, string folder, string file)
    {
        Directory.CreateDirectory(Path.Combine(root, folder));
        string path = Path.Combine(root, folder, file);
        File.WriteAllText(path, Svg);
        return path;
    }
}
