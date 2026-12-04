using System.IO.Compression;
using LoupixDeck.Plugin.LPlugBridge.Hosting;

namespace LoupixDeck.Plugin.LPlugBridge.Packages;

public sealed class InstallResult
{
    public bool Ok { get; init; }
    public string Name { get; init; } = "";
    public string Error { get; init; } = "";
    public PackageRuntime Runtime { get; init; }
    public int OpenersRewritten { get; init; }
    public int ReferencesSwapped { get; init; }
}

/// <summary>
/// Unpacks a <c>.lplug4</c> into its own folder under the packages root. An entry that would
/// land outside that folder is refused. An existing install of the same plugin is replaced.
/// </summary>
public static class PackageInstaller
{
    public static InstallResult Install(string packagePath, string packagesRoot, HostLayout host)
    {
        if (!File.Exists(packagePath))
            return Fail("the file does not exist");

        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(packagePath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Fail(Path.GetFileName(packagePath) + " is not a Loupedeck plugin package");
        }

        using (archive)
        {
            HashSet<string> names = archive.Entries
                .Select(e => e.FullName.Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            ZipArchiveEntry? metadata = archive.Entries.FirstOrDefault(e =>
            {
                string name = e.FullName.Replace('\\', '/');
                return name == LoupedeckPackage.MetadataPath || name == LoupedeckPackage.MetadataAtRoot;
            });
            if (metadata == null)
                return Fail(Path.GetFileName(packagePath) + " has no " + LoupedeckPackage.MetadataPath);

            string text;
            using (StreamReader reader = new(metadata.Open()))
                text = reader.ReadToEnd();

            Dictionary<string, string> fields = LoupedeckPackage.Parse(text);
            fields.TryGetValue("name", out string? name);
            if (!LoupedeckPackage.ValidName(name))
                return Fail("the package name cannot be installed");

            string start = LoupedeckPackage.EntryOf(fields, names);
            if (start.Length == 0)
                return Fail(name + " has no build for this system");

            Directory.CreateDirectory(packagesRoot);
            string staging = Path.Combine(packagesRoot, ".install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                Extract(archive, staging);
                PackageInfo info = LoupedeckPackage.Describe(fields, start);

                Conversion conversion = new();
                if (info.Runtime == PackageRuntime.DotNet && PackageConverter.Needed)
                {
                    string entryFile = Path.Combine(staging, info.Entry.Replace('/', Path.DirectorySeparatorChar));
                    conversion = PackageConverter.Apply(staging, host.ShimAssembly, host.StandInDirectory(entryFile));
                }

                string destination = Path.Combine(packagesRoot, name!);
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
                Directory.Move(staging, destination);

                return new InstallResult
                {
                    Ok = true,
                    Name = info.Name,
                    Runtime = info.Runtime,
                    OpenersRewritten = conversion.OpenersRewritten,
                    ReferencesSwapped = conversion.ReferencesSwapped,
                };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                           or BadImageFormatException)
            {
                TryDelete(staging);
                return Fail("could not install " + name + ": " + ex.Message);
            }
        }
    }

    /// <summary>Removes an installed package folder. Returns false when it could not be removed.</summary>
    public static bool Uninstall(string packagesRoot, string name)
    {
        if (!LoupedeckPackage.ValidName(name))
            return false;

        string directory = Path.Combine(packagesRoot, name);
        if (!Directory.Exists(directory))
            return true;

        return TryDelete(directory);
    }

    private static void Extract(ZipArchive archive, string destination)
    {
        string root = Path.GetFullPath(destination);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (name.Length == 0)
                continue;

            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!string.Equals(target, root, StringComparison.Ordinal) &&
                !target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IOException("'" + entry.FullName + "' points outside the package");

            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static bool TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static InstallResult Fail(string error) => new() { Error = error };
}
