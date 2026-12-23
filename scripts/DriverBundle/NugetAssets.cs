using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DriverBundle;

internal static class NugetAssets
{
    // File-based license declarations are reviewed by content. Fail closed if the license changes.
    static readonly HashSet<string> ReviewedMit = new(StringComparer.OrdinalIgnoreCase)
    {
        "2c054dee8bb260c9dd57d4728041f96f182eb474f254a6f16c75e6aa02b05d6e", // TwinCAT ADS
        "dafb7de77796bf6adf2544f7b27560f41b11b5be4391b2324e5a6fb335888ecd", // MQTTnet
        "f3bf474c62109fbe7b81345419eff56bfd6e5b539accc877a9b840e2e7a5176b", // BitFaster
        "3927c73bc0abbd9327364bcfdcbb7d8a7be50c05c2948fcfb49a45b165bda737"  // OPC UA
    };

    public static byte[] ReadEntry(this ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException($"Missing package asset {name}.");
        if (entry.Length is <= 0 or > 128 * 1024 * 1024) throw new InvalidDataException($"Invalid size for {name}.");
        byte[] bytes = new byte[entry.Length];
        using var source = entry.Open();
        source.ReadExactly(bytes);
        return bytes;
    }

    public static XElement Metadata(this ZipArchive archive)
    {
        using var stream = archive.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)).Open();
        return XDocument.Load(stream).Root!.Elements().Single(x => x.Name.LocalName == "metadata");
    }

    public static string? Field(this XElement metadata, string name) =>
        metadata.Element(metadata.Name.Namespace + name)?.Value;

    public static void AddPackage(this BundlePlan plan, JsonElement root, string key, JsonElement target)
    {
        string[] fields = key.Split('/');
        string id = fields[0], version = fields[1];
        Files.Child(".", id);
        Files.Child(".", version);
        var assets = new List<(string Kind, string Asset)>();
        foreach (var kind in new[] { "runtime", "native", "resource" })
        {
            if (!target.TryGetProperty(kind, out var group)) continue;
            foreach (var asset in group.EnumerateObject())
            {
                if (Path.GetFileName(asset.Name) == "_._") continue;
                if (kind == "resource" || !asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !(kind == "native" && Path.GetExtension(asset.Name) is ".so" or ".dylib"))
                    throw new InvalidDataException($"Review unexpected {kind} asset {asset.Name} before packaging.");
                assets.Add((kind, asset.Name));
            }
        }
        // The restore graph also includes empty meta packages and native implementations for other RIDs.
        if (assets.Count == 0) return;

        var item = root.GetProperty("libraries").GetProperty(key);
        string path = item.GetProperty("path").GetString()!;
        if (!Files.Names.Equals(path, key)) throw new InvalidDataException($"Unexpected cache path for {key}.");
        string folder = root.GetProperty("packageFolders").EnumerateObject().Select(p => Path.Combine(p.Name, path))
            .FirstOrDefault(Directory.Exists) ?? throw new IOException($"Restore {key} before packaging.");
        string sha = item.GetProperty("sha512").GetString()!;
        using var cached = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, ".nupkg.metadata")));
        if (cached.RootElement.GetProperty("contentHash").GetString() != sha)
            throw new InvalidDataException($"NuGet content hash mismatch for {key}.");

        string packageFile = Path.Combine(folder, $"{id}.{version}.nupkg".ToLowerInvariant());
        using var archive = ZipFile.OpenRead(packageFile);
        var metadata = archive.Metadata();
        if (!Files.Names.Equals(metadata.Field("id"), id) || metadata.Field("version") != version)
            throw new InvalidDataException($"Package identity mismatch for {key}.");
        string license = $"licenses/{id}.{version}.txt";
        AddLicense(plan, archive, metadata, id, version, license);
        plan.Register(new(id, version, "package", "MIT", license, sha, $"https://www.nuget.org/packages/{key}"));

        foreach (var (kind, name) in assets)
        {
            byte[] data = archive.ReadEntry(name);
            string file = Path.GetFileName(name);
            if (file.StartsWith("DBI.Drivers.", StringComparison.OrdinalIgnoreCase) ||
                file.StartsWith("Fwlib", StringComparison.OrdinalIgnoreCase) ||
                file.Contains("testhost", StringComparison.OrdinalIgnoreCase) ||
                file.StartsWith("xunit", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unexpected runtime asset {file}.");
            string restored = Path.Combine(folder, name);
            if (Files.Hash(data) != Files.HashFile(restored)) throw new InvalidDataException($"Restored asset differs from {key}/{name}.");
            var assembly = kind == "runtime" ? AssemblyName.GetAssemblyName(restored).Version?.ToString() : null;
            plan.Add(file, kind, id, version, name, data, assembly);
        }
    }

    static void AddLicense(BundlePlan plan, ZipArchive archive, XElement metadata, string id, string version, string destination)
    {
        var license = metadata.Element(metadata.Name.Namespace + "license");
        string? declaration = license?.Attribute("type")?.Value;
        var file = archive.Entries.FirstOrDefault(e => e.FullName.ToUpperInvariant() is "LICENSE" or "LICENSE.TXT" or "LICENSE.MD");
        string source = file?.FullName ?? "MIT";
        byte[] terms;
        if (declaration == "file")
        {
            source = license!.Value;
            terms = archive.ReadEntry(source);
            if (!ReviewedMit.Contains(Files.Hash(terms)))
                throw new InvalidDataException($"Review the changed license for {id} {version}.");
        }
        else if (declaration == "expression" && license!.Value == "MIT")
        {
            var copyright = metadata.Field("copyright");
            if (file == null && string.IsNullOrWhiteSpace(copyright)) throw new InvalidDataException($"Missing MIT notice for {id}.");
            terms = file == null ? Encoding.UTF8.GetBytes(Files.Mit(copyright!)) : archive.ReadEntry(source);
        }
        else if (id == "Sharp7" && version == "1.1.84" &&
            metadata.Field("licenseUrl") == "https://raw.githubusercontent.com/fbarresi/Sharp7/master/LICENSE")
        {
            source = metadata.Field("licenseUrl")!;
            terms = Encoding.UTF8.GetBytes(Files.Mit("Copyright (c) 2018 Federico Barresi"));
        }
        else throw new InvalidDataException($"License review required for {id} {version}.");

        plan.Add(destination, "license", id, version, source, terms);
        foreach (var notice in archive.Entries.Where(e => e.FullName.Equals("THIRD-PARTY-NOTICES.TXT", StringComparison.OrdinalIgnoreCase)))
            plan.Add($"licenses/{id}.{version}.notices.txt", "notice", id, version, notice.FullName, archive.ReadEntry(notice.FullName));
    }
}
