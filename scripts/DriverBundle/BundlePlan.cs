using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace DriverBundle;

internal sealed record BundleFile(string Name, string Kind, string Owner, string Version, string? AssemblyVersion,
    string SourceAsset, long Size, string Sha256);

internal sealed record Library(string Id, string Version, string Type, string License, string LicenseFile,
    string? PackageSha512, string? PackageUrl);

internal sealed record BundleManifest(int SchemaVersion, string Module, string Version, string Configuration,
    string TargetFramework, string RuntimeIdentifier, string SdkVersion, string Commit, bool WorkingTreeDirty,
    string? ExternalRequirement, Library[] Libraries, BundleFile[] Files);

internal sealed record BuildContext(string Rid, string Sdk, string Commit, bool Dirty);

internal static class Files
{
    public static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static string Child(string directory, string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or '+')))
            throw new InvalidDataException($"Unexpected file or directory name '{name}'.");
        return Path.Combine(directory, name);
    }

    public static string Artifact(string name) => Child(Path.GetFullPath("artifacts"), name);

    public static void NoLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Refusing a link or junction in the output: {path}");
    }

    public static string[] Projects()
    {
        var projects = XDocument.Load("DBI.Drivers.slnx").Root!.Elements("Project")
            .Select(x => x.Attribute("Path")!.Value).ToArray();
        foreach (string path in projects)
        {
            var id = Path.GetFileNameWithoutExtension(path);
            if (path != $"{id}/{id}.csproj" || !id.StartsWith("DBI.Drivers.", StringComparison.Ordinal) ||
                id.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException($"Unexpected library project {path}.");
        }
        if (projects.Length == 0) throw new InvalidDataException("No library projects in solution.");
        return projects.Select(path => Path.GetFileNameWithoutExtension(path)).Order(StringComparer.Ordinal).ToArray();
    }

    public static string Mit(string notice)
    {
        var template = File.ReadAllText("scripts/DriverBundle/MitNotice.txt").ReplaceLineEndings("\n");
        return template.Replace("{copyright}", notice);
    }
}

internal sealed class BundlePlan(string id, string version, BuildContext build)
{
    readonly Dictionary<string, (BundleFile Info, byte[] Content)> _assets = new(Files.Names);
    readonly List<Library> _libraries = [];
    public string Id => id;
    public string Version => version;
    public string RuntimeIdentifier => build.Rid;
    public string Module => Id["DBI.Drivers.".Length..];
    public IEnumerable<BundleFile> Assets => _assets.Values.Select(a => a.Info);
    public byte[] Contents(string name) => _assets[name].Content;

    public void Register(Library item)
    {
        if (_libraries.Any(p => Files.Names.Equals(item.Id, p.Id)))
            throw new InvalidDataException($"Duplicate dependency {item.Id} in {Id}.");
        _libraries.Add(item);
    }

    public void Add(string name, string kind, string owner, string release, string source, byte[] data,
        string? assemblyVersion = null)
    {
        if (name.StartsWith("licenses/", StringComparison.Ordinal))
            Files.Child("licenses", name["licenses/".Length..]);
        else Files.Child(".", name);
        var info = new BundleFile(name, kind, owner, release, assemblyVersion, source, data.Length, Files.Hash(data));
        if (_assets.TryGetValue(name, out var prior))
        {
            if (prior.Info != info) throw new InvalidDataException($"Conflicting {name} from {prior.Info.Owner} and {owner}.");
            return;
        }
        _assets.Add(name, (info, data));
    }

    public void AddProject(string name, string release)
    {
        string filename = name + ".dll";
        string path = Path.Combine(name, "bin", "Release", "net8.0", filename);
        var assembly = AssemblyName.GetAssemblyName(path);
        if (assembly.Name != name) throw new InvalidDataException($"Wrong assembly for {name}.");
        Add(filename, "project", name, release, filename, File.ReadAllBytes(path), assembly.Version!.ToString());
        Register(new(name, release, "project", "MIT", "LICENSE.txt", null, null));
    }

    public BundleManifest Manifest => new(1, Id, Version, "Release", "net8.0", build.Rid, build.Sdk, build.Commit,
        build.Dirty, Module == "Fanuc" ? "Native CNC access requires a separately licensed FANUC FOCAS2 SDK for Windows x86 or x64." : null,
        _libraries.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(),
        Assets.OrderBy(x => x.Name, StringComparer.Ordinal).ToArray());

    public void Write(string outputDirectory)
    {
        var folder = Files.Child(outputDirectory, Module);
        if (Directory.Exists(folder)) throw new IOException($"Output already exists: {folder}");
        Directory.CreateDirectory(Path.Combine(folder, "licenses"));
        foreach (var (filename, entry) in _assets)
            File.WriteAllBytes(Path.Combine(folder, filename), entry.Content);
        File.WriteAllBytes(Path.Combine(folder, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(Manifest, Files.Json));
    }
}
