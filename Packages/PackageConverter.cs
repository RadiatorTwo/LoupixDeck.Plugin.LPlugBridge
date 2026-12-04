using Mono.Cecil;
using Mono.Cecil.Cil;

namespace LoupixDeck.Plugin.LPlugBridge.Packages;

/// <summary>What an install changed in a .NET plugin's assemblies.</summary>
public sealed class Conversion
{
    public int OpenersRewritten { get; init; }
    public int ReferencesSwapped { get; init; }
}

/// <summary>
/// Rewrites a plugin's assemblies so the calls that open a file or an address go through
/// <c>Loupedeck.LinuxHost.ProcessShim</c> in the host's PluginApi.dll, and so a named assembly
/// reference can be pointed at a stand-in DLL dropped in beside the plugin. The first copy of
/// each file is kept under <c>.orig</c>.
/// </summary>
public static class PackageConverter
{
    /// <summary>
    /// True where a plugin's assemblies are rewritten. On Windows the plugin runs on the system it
    /// was built for: Process.Start and the Windows libraries work as they are.
    /// </summary>
    public static bool Needed => !OperatingSystem.IsWindows();

    /// <summary>Assemblies a Linux stand-in can replace, when that DLL is present.</summary>
    public static readonly string[] StandInNames =
    [
        "WindowsInput",
        "AudioSwitcher.AudioApi",
        "AudioSwitcher.AudioApi.CoreAudio",
    ];

    public static Conversion Apply(string pluginDirectory, string shimAssemblyPath, string? standInDirectory)
    {
        int openers = 0;
        int swapped = 0;
        if (!Directory.Exists(pluginDirectory) || !File.Exists(shimAssemblyPath))
            return new Conversion();

        List<string> assemblies = Assemblies(pluginDirectory).ToList();
        using ModuleDefinition shim = ModuleDefinition.ReadModule(shimAssemblyPath);
        foreach (string path in assemblies)
            openers += RedirectOpeners(path, pluginDirectory, shim);

        if (!string.IsNullOrEmpty(standInDirectory) && Directory.Exists(standInDirectory))
        {
            foreach (string name in StandInNames)
            {
                string standIn = Path.Combine(standInDirectory, name + ".dll");
                if (!File.Exists(standIn))
                    continue;
                swapped += SwapReference(pluginDirectory, name, standIn);
            }
        }

        return new Conversion { OpenersRewritten = openers, ReferencesSwapped = swapped };
    }

    /// <summary>Points every reference to <paramref name="assemblyName"/> at the stand-in's version and clears its strong name.</summary>
    public static int SwapReference(string pluginDirectory, string assemblyName, string standInPath)
    {
        int count = 0;
        using ModuleDefinition standIn = ModuleDefinition.ReadModule(standInPath);
        AssemblyNameDefinition identity = standIn.Assembly.Name;
        foreach (string path in Assemblies(pluginDirectory))
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(path), assemblyName, StringComparison.OrdinalIgnoreCase))
                continue;
            ModuleDefinition module;
            try
            {
                module = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true });
            }
            catch (BadImageFormatException)
            {
                continue;
            }
            using (module)
            {
                List<AssemblyNameReference> hits = module.AssemblyReferences.Where(r => r.Name == assemblyName).ToList();
                if (hits.Count == 0)
                    continue;
                foreach (AssemblyNameReference reference in hits)
                {
                    reference.Version = identity.Version;
                    reference.PublicKeyToken = Array.Empty<byte>();
                    reference.PublicKey = null!;
                    reference.HasPublicKey = false;
                }
                Backup(pluginDirectory, path);
                module.Write(path);
                count++;
            }
        }

        string copy = Path.Combine(pluginDirectory, assemblyName + ".dll");
        if (!string.Equals(Path.GetFullPath(copy), Path.GetFullPath(standInPath), StringComparison.Ordinal))
        {
            if (File.Exists(copy))
                Backup(pluginDirectory, copy);
            File.Copy(standInPath, copy, overwrite: true);
        }
        return count;
    }

    private static int RedirectOpeners(string path, string pluginDirectory, ModuleDefinition shim)
    {
        ModuleDefinition module;
        try
        {
            module = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true });
        }
        catch (BadImageFormatException)
        {
            return 0;
        }
        using (module)
        {
            int count = 0;
            foreach (TypeDefinition type in module.GetTypes())
            {
                foreach (MethodDefinition method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        if (instruction.Operand is not MethodReference target)
                            continue;
                        if (target.Name != "Start" || target.DeclaringType.FullName != "System.Diagnostics.Process")
                            continue;
                        MethodDefinition? replacement = Match(shim, target);
                        if (replacement == null)
                            continue;
                        MethodReference imported = module.ImportReference(replacement);
                        Rescope(module, imported.DeclaringType, shim.Assembly.Name.Name);
                        instruction.OpCode = OpCodes.Call;
                        instruction.Operand = imported;
                        count++;
                    }
                }
            }
            if (count == 0)
                return 0;
            Backup(pluginDirectory, path);
            module.Write(path);
            return count;
        }
    }

    /// <summary>Keeps a single reference to an assembly when the rewrite added a second one.</summary>
    private static void Rescope(ModuleDefinition module, TypeReference imported, string assemblyName)
    {
        List<AssemblyNameReference> refs = module.AssemblyReferences.Where(r => r.Name == assemblyName).ToList();
        if (refs.Count < 2)
            return;
        AssemblyNameReference keep = refs[0];
        foreach (AssemblyNameReference extra in refs.Skip(1))
        {
            foreach (TypeReference type in module.GetTypeReferences().Where(t => t.Scope == extra))
                type.Scope = keep;
            if (imported.Scope == extra)
                imported.Scope = keep;
            module.AssemblyReferences.Remove(extra);
        }
    }

    private static MethodDefinition? Match(ModuleDefinition shim, MethodReference target)
    {
        TypeDefinition? type = shim.GetType("Loupedeck.LinuxHost.ProcessShim");
        if (type == null)
            return null;
        string signature = string.Join(",", target.Parameters.Select(p => p.ParameterType.FullName));
        return type.Methods.FirstOrDefault(m =>
            m.Name == "Start" && m.IsStatic && !target.HasThis &&
            string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName)) == signature);
    }

    private static IEnumerable<string> Assemblies(string root)
    {
        foreach (string path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, path);
            if (relative.StartsWith(".orig" + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relative.StartsWith(".orig/", StringComparison.Ordinal))
                continue;
            if (string.Equals(Path.GetFileName(path), "Loupedeck.LinuxHost.dll", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(path), "PluginApi.dll", StringComparison.OrdinalIgnoreCase))
                continue;
            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                yield return path;
        }
    }

    private static void Backup(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        string kept = Path.Combine(root, ".orig", relative);
        if (File.Exists(kept))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.Copy(path, kept);
    }
}
