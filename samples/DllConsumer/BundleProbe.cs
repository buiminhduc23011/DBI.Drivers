using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

internal static class BundleProbe
{
    // Resolve each bundle in its own context so an unrelated SDK or consumer reference cannot mask
    // missing dependencies. The only permitted fallback is the installed .NET runtime.
    public static void Verify(string bundles)
    {
        int count = 0;
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        foreach (var directory in Directory.GetDirectories(Path.GetFullPath(bundles)))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "manifest.json")));
            var root = json.RootElement;
            string id = root.GetProperty("module").GetString()!;
            var context = new AssemblyLoadContext(id, isCollectible: true);
            try
            {
                var local = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in root.GetProperty("files").EnumerateArray())
                {
                    var name = entry.GetProperty("name").GetString()!;
                    if (name.Contains("..") || Path.IsPathRooted(name)) throw new InvalidDataException(name);
                    string path = Path.Combine(directory, name);
                    using var stream = File.OpenRead(path);
                    if (Convert.ToHexString(SHA256.HashData(stream)) != entry.GetProperty("sha256").GetString())
                        throw new InvalidDataException($"Hash mismatch for {id}/{name}");
                    if (entry.GetProperty("kind").GetString() is not ("project" or "runtime")) continue;
                    if (Path.GetFileName(name) != name) throw new InvalidDataException(name);
                    var assembly = context.LoadFromAssemblyPath(path);
                    local.Add(assembly.GetName().Name!, assembly);
                }
                if (!local.ContainsKey(id)) throw new InvalidDataException($"Missing {id}");
                foreach (var assembly in local.Values)
                {
                    foreach (var dependency in assembly.GetReferencedAssemblies())
                    {
                        var resolved = context.LoadFromAssemblyName(dependency);
                        if (!local.ContainsKey(dependency.Name!) && !string.Equals(Path.GetDirectoryName(resolved.Location),
                            runtime, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException($"Unlisted reference {id} -> {dependency.Name}");
                    }
                }
                _ = local[id].GetExportedTypes();
                count++;
            }
            finally { context.Unload(); }
        }
        if (count == 0) throw new InvalidDataException("No driver bundles.");
        Console.WriteLine($"Verified the managed references and hashes for {count} isolated driver bundles.");
    }
}
