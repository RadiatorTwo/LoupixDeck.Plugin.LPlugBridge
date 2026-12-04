using LoupixDeck.Plugin.LPlugBridge.Packages;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace LoupixDeck.Plugin.LPlugBridge.Tests;

public class ConverterTests
{
    [Fact]
    public void ProcessStartIsPointedAtTheHostOpener()
    {
        string host = TestFiles.HostBuild();
        string root = TestFiles.NewRoot();
        string plugin = Path.Combine(root, "Plugin.dll");
        WriteOpener(plugin);

        Conversion conversion = PackageConverter.Apply(root, Path.Combine(host, "PluginApi.dll"), null);

        Assert.Equal(1, conversion.OpenersRewritten);
        Assert.True(File.Exists(Path.Combine(root, ".orig", "Plugin.dll")));
        using ModuleDefinition module = ModuleDefinition.ReadModule(plugin);
        Instruction call = module.GetType("Opener").Methods.Single(m => m.Name == "Go").Body.Instructions
            .Single(i => i.OpCode == OpCodes.Call);
        MethodReference target = (MethodReference)call.Operand;
        Assert.Equal("Loupedeck.LinuxHost.ProcessShim", target.DeclaringType.FullName);
        Assert.Equal("PluginApi", target.DeclaringType.Scope.Name);
    }

    [Fact]
    public void AnAssemblyReferenceCanBePointedAtAStandIn()
    {
        string root = TestFiles.NewRoot();
        string standIns = Path.Combine(root, "standins");
        Directory.CreateDirectory(standIns);
        string standIn = Path.Combine(standIns, "WindowsInput.dll");
        AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("WindowsInput", new Version(1, 2, 3, 0)), "WindowsInput", ModuleKind.Dll).Write(standIn);

        string plugin = Path.Combine(root, "plugin");
        Directory.CreateDirectory(plugin);
        WriteReference(Path.Combine(plugin, "Sample.dll"));

        int swapped = PackageConverter.SwapReference(plugin, "WindowsInput", standIn);

        Assert.Equal(1, swapped);
        using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(plugin, "Sample.dll"));
        AssemblyNameReference reference = module.AssemblyReferences.Single(r => r.Name == "WindowsInput");
        Assert.Equal(new Version(1, 2, 3, 0), reference.Version);
        Assert.False(reference.HasPublicKey);
        Assert.True(File.Exists(Path.Combine(plugin, "WindowsInput.dll")));
    }

    private static void WriteOpener(string path)
    {
        AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("Plugin", new Version(1, 0, 0, 0)), "Plugin", ModuleKind.Dll);
        ModuleDefinition module = assembly.MainModule;
        TypeDefinition type = new("", "Opener", TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object);
        MethodDefinition method = new("Go", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
        type.Methods.Add(method);
        module.Types.Add(type);
        MethodReference start = module.ImportReference(typeof(System.Diagnostics.Process).GetMethod("Start", [typeof(string)])!);
        ILProcessor il = method.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldstr, "https://example.com"));
        il.Append(il.Create(OpCodes.Call, start));
        il.Append(il.Create(OpCodes.Pop));
        il.Append(il.Create(OpCodes.Ret));
        assembly.Write(path);
    }

    private static void WriteReference(string path)
    {
        AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("Sample", new Version(1, 0, 0, 0)), "Sample", ModuleKind.Dll);
        assembly.MainModule.AssemblyReferences.Add(new AssemblyNameReference("WindowsInput", new Version(9, 0, 0, 0))
        {
            PublicKeyToken = [1, 2, 3, 4, 5, 6, 7, 8],
        });
        assembly.Write(path);
    }
}
