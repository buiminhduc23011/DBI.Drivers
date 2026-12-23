using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DriverBundle;

internal static class Build
{
    public static BundlePlan[] Plans(BuildContext context)
    {
        string[] ids = Files.Projects();
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            var properties = XDocument.Load($"{id}/{id}.csproj").Root!.Elements("PropertyGroup");
            if (properties.Elements("PackageLicenseExpression").Single().Value != "MIT" ||
                properties.Elements("TargetFramework").Single().Value != "net8.0")
                throw new InvalidDataException($"Review the license or target of {id}.");
            versions.Add(id, properties.Elements("Version").Single().Value);
        }

        return ids.Select(id =>
        {
            var plan = new BundlePlan(id, versions[id], context);
            plan.AddProject(id, versions[id]);
            plan.Add("LICENSE.txt", "license", id, plan.Version, "MIT",
                Encoding.UTF8.GetBytes(Files.Mit("Copyright (c) DBI")));
            using var assets = JsonDocument.Parse(File.ReadAllBytes($"{id}/obj/project.assets.json"));
            var root = assets.RootElement;
            var target = root.GetProperty("targets").GetProperty("net8.0/" + context.Rid);
            foreach (var entry in target.EnumerateObject())
            {
                switch (entry.Value.GetProperty("type").GetString())
                {
                    case "project":
                        var key = entry.Name.Split('/');
                        if (key.Length != 2 || !versions.TryGetValue(key[0], out var version) || key[1] != version)
                            throw new InvalidDataException($"Unknown or inconsistent project reference {entry.Name}.");
                        plan.AddProject(key[0], version);
                        break;
                    case "package":
                        plan.AddPackage(root, entry.Name, entry.Value);
                        break;
                    default: throw new InvalidDataException($"Unknown dependency {entry.Name}.");
                }
            }
            return plan;
        }).ToArray();
    }

    public static void CheckPackages(BundlePlan[] plans, string folder)
    {
        Files.NoLink(folder);
        var allowed = new HashSet<string>(plans.Select(p => $"{p.Id}.{p.Version}.nupkg"), Files.Names);
        foreach (var plan in plans)
        {
            var project = XDocument.Load($"{plan.Id}/{plan.Id}.csproj");
            if (project.Descendants("IncludeSymbols").Any(e => e.Value == "true"))
                allowed.Add($"{plan.Id}.{plan.Version}.snupkg");
        }
        foreach (var file in Directory.EnumerateFileSystemEntries(folder))
        {
            Files.NoLink(file);
            if (!File.Exists(file) || !allowed.Remove(Path.GetFileName(file)))
                throw new InvalidDataException($"Unexpected package entry: {file}.");
        }
        if (allowed.Count != 0) throw new InvalidDataException($"Missing packages {string.Join(", ", allowed)}.");
        var packages = Directory.GetFiles(folder, "*.nupkg");
        if (packages.Length != plans.Length) throw new InvalidDataException("Unexpected NuGet package count.");
        foreach (var plan in plans)
        {
            string id = plan.Id;
            using var archive = ZipFile.OpenRead(Files.Child(folder, $"{id}.{plan.Version}.nupkg"));
            var metadata = archive.Metadata();
            if (metadata.Field("id") != id || metadata.Field("version") != plan.Version || metadata.Field("license") != "MIT"
                || metadata.Element(metadata.Name.Namespace + "repository")?.Attribute("commit")?.Value != plan.Manifest.Commit)
                throw new InvalidDataException($"Check NuGet identity, license and source commit for {id}.");
            var contents = new HashSet<string>(StringComparer.Ordinal)
            {
                "_rels/.rels", id + ".nuspec", "[Content_Types].xml", "README.md", $"lib/net8.0/{id}.dll"
            };
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.StartsWith("package/services/metadata/core-properties/", StringComparison.Ordinal)
                    && entry.FullName.EndsWith(".psmdcp", StringComparison.Ordinal)) continue;
                if (!contents.Remove(entry.FullName)) throw new InvalidDataException($"Unexpected content {entry.FullName} in {id}.");
            }
            if (contents.Count != 0 || !archive.ReadEntry($"lib/net8.0/{id}.dll").AsSpan().SequenceEqual(plan.Contents(id + ".dll")))
                throw new InvalidDataException($"Missing metadata or incorrect DLL in {id}.");

            var project = XDocument.Load($"{id}/{id}.csproj");
            var direct = project.Descendants("ProjectReference")
                .Select(x => Path.GetFileNameWithoutExtension(x.Attribute("Include")!.Value.Replace('\\', '/')))
                .Concat(project.Descendants("PackageReference").Select(x => x.Attribute("Include")!.Value))
                .ToDictionary(n => n, n => plan.Manifest.Libraries.Single(l => l.Id == n).Version, Files.Names);
            foreach (var dependency in metadata.Descendants(metadata.Name.Namespace + "dependency"))
            {
                var name = dependency.Attribute("id")!.Value;
                if (!direct.Remove(name, out var version) || version != dependency.Attribute("version")!.Value)
                    throw new InvalidDataException($"Unexpected NuGet dependency {name} in {id}.");
            }
            if (direct.Count > 0) throw new InvalidDataException($"Missing NuGet dependencies in {id}.");
            var symbols = Files.Child(folder, $"{id}.{plan.Version}.snupkg");
            if (File.Exists(symbols))
            {
                using var pdb = ZipFile.OpenRead(symbols);
                if (pdb.Entries.Any(e => e.FullName is not ("_rels/.rels" or "[Content_Types].xml") &&
                    e.FullName != $"{id}.nuspec" && e.FullName != $"lib/net8.0/{id}.pdb" &&
                    !e.FullName.EndsWith(".psmdcp", StringComparison.Ordinal)))
                    throw new InvalidDataException($"Unexpected file in symbol package for {id}.");
                if (!pdb.ReadEntry($"lib/net8.0/{id}.pdb").AsSpan().SequenceEqual(File.ReadAllBytes($"{id}/bin/Release/net8.0/{id}.pdb")))
                    throw new InvalidDataException($"Wrong debug symbols in package for {id}.");
            }
        }
    }

    public static void Write(BundlePlan[] plans, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var plan in plans) plan.Write(folder);
        Verify(plans, folder);
    }

    public static void Verify(BundlePlan[] plans, string folder)
    {
        Files.NoLink(folder);
        var expected = plans.Select(p => p.Module).ToHashSet(Files.Names);
        foreach (var directory in Directory.EnumerateFileSystemEntries(folder))
        {
            Files.NoLink(directory);
            if (!Directory.Exists(directory) || !expected.Remove(Path.GetFileName(directory)))
                throw new InvalidDataException($"Unexpected entry {directory}.");
        }
        if (expected.Count > 0) throw new InvalidDataException($"Missing modules {string.Join(", ", expected)}.");
        foreach (var plan in plans)
        {
            var dir = Files.Child(folder, plan.Module);
            var required = plan.Assets.ToDictionary(f => f.Name, f => f.Sha256, Files.Names);
            required.Add("manifest.json", Files.Hash(JsonSerializer.SerializeToUtf8Bytes(plan.Manifest, Files.Json)));
            void Inspect(string path)
            {
                foreach (var item in Directory.EnumerateFileSystemEntries(path))
                {
                    Files.NoLink(item);
                    var name = Path.GetRelativePath(dir, item).Replace('\\', '/');
                    if (name == "licenses" && Directory.Exists(item)) { Inspect(item); continue; }
                    if (!required.Remove(name, out var hash) || !File.Exists(item) || Files.HashFile(item) != hash)
                        throw new InvalidDataException($"Unexpected or outdated asset {plan.Module}/{name}.");
                }
            }
            Inspect(dir);
            if (required.Count > 0) throw new InvalidDataException($"Missing {plan.Module}: {string.Join(", ", required.Keys)}.");
        }
        Console.WriteLine($"Verified {plans.Length} modules and {plans.Sum(p => p.Assets.Count())} files for {plans[0].Manifest.RuntimeIdentifier}.");
    }
}
