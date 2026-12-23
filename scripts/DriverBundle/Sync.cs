namespace DriverBundle;

internal static class Sync
{
    // Original consumers provide Sharp7 and System.IO.Ports via their own package references.
    static readonly HashSet<string> Original = new(["Modbus", "Delta.PLC", "Omron", "Siemens"], Files.Names);
    sealed record Change(string Path, string OldHash, string NewHash, byte[] Bytes)
    {
        public string Stage { get; } = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        public string Backup { get; } = Path + "." + Guid.NewGuid().ToString("N") + ".bak";
    }

    public static void Run(BundlePlan[] plans, IEnumerable<string> destinations, bool check)
    {
        var names = plans.ToDictionary(p => p.Id + ".dll", Files.Names);
        var issues = new List<string>();
        var changes = new List<Change>();
        var roots = new HashSet<string>(OperatingSystem.IsWindows() ? Files.Names : StringComparer.Ordinal);
        int drivers = 0;
        foreach (string directory in destinations)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            if (!roots.Add(root)) continue;
            Files.NoLink(root);
            var files = Directory.EnumerateFiles(root).ToDictionary(p => Path.GetFileName(p), Files.Names);
            var modules = files.Keys.Where(names.ContainsKey).Select(file => names[file]).ToArray();
            if (modules.Length == 0) issues.Add($"No DBI driver DLLs in {root}");
            var required = new Dictionary<string, (BundlePlan Plan, BundleFile Asset)>(Files.Names);
            foreach (var plan in modules)
            {
                foreach (var file in plan.Assets)
                {
                    if (file.Kind is "license" or "notice") continue;
                    if (file.Kind != "project" && Original.Contains(plan.Module)) continue;
                    if (required.TryGetValue(file.Name, out var prior) &&
                        (prior.Asset.Sha256 != file.Sha256 || prior.Asset.Version != file.Version))
                    {
                        issues.Add($"Dependency conflict {file.Name} in {root}: {prior.Plan.Module} needs {prior.Asset.Version}, " +
                            $"{plan.Module} needs {file.Version}. Use separate directories.");
                        continue;
                    }
                    required.TryAdd(file.Name, (plan, file));
                }
            }
            foreach (var (plan, file) in required.Values)
            {
                if (!files.TryGetValue(file.Name, out var path))
                {
                    issues.Add($"{plan.Module} requires {file.Name} in {root}");
                    continue;
                }
                Files.NoLink(path);
                string hash = Files.HashFile(path);
                if (file.Kind != "project")
                {
                    if (hash != file.Sha256) issues.Add($"Dependency mismatch at {path}. Expected {file.Owner} {file.Version} " +
                        $"for {plan.RuntimeIdentifier}. External libraries will not be overwritten.");
                    continue;
                }
                drivers++;
                if (hash == file.Sha256) continue;
                if (check) issues.Add($"Outdated DLL at {path}");
                else changes.Add(new(path, hash, file.Sha256, plan.Contents(file.Name)));
            }
        }
        if (roots.Count == 0) throw new ArgumentException("At least one explicit destination is required.");
        if (issues.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, issues));
        if (!check) Apply(changes);
        Console.WriteLine($"Verified {drivers} DLLs.");
    }

    static void Apply(List<Change> changes)
    {
        var replaced = new Stack<Change>();
        try
        {
            // All destinations passed preflight. Stage on the same volume before modifying the first library.
            foreach (var change in changes)
            {
                using (var file = new FileStream(change.Stage, FileMode.CreateNew, FileAccess.Write))
                    file.Write(change.Bytes);
                if (Files.HashFile(change.Stage) != change.NewHash)
                    throw new IOException($"Staging verification failed for {change.Path}");
            }
            foreach (var change in changes)
            {
                Files.NoLink(change.Path);
                if (Files.HashFile(change.Path) != change.OldHash)
                    throw new IOException($"Destination changed during synchronization: {change.Path}");
                File.Replace(change.Stage, change.Path, change.Backup);
                replaced.Push(change);
                if (Files.HashFile(change.Path) != change.NewHash)
                    throw new IOException($"Copy verification failed for {change.Path}");
            }
        }
        catch (Exception error)
        {
            var failures = new List<Exception> { error };
            foreach (var change in replaced)
            {
                try { File.Replace(change.Backup, change.Path, null); }
                catch (Exception ex)
                {
                    failures.Add(new IOException($"Restore the retained backup {change.Backup}. {ex.Message}"));
                }
            }
            if (failures.Count > 1) throw new AggregateException(failures);
            throw;
        }
        finally
        {
            foreach (var change in changes)
                if (File.Exists(change.Stage)) File.Delete(change.Stage);
        }
        foreach (var change in changes)
        {
            File.Delete(change.Backup);
            Console.WriteLine($"Updated {change.Path}");
        }
    }
}
