using DriverBundle;

try
{
    if (args.Length >= 3 && args[0] is "sync" or "check-sync" or "test-sync")
    {
        var local = new BuildContext(args[1], args[2], "", true);
        var syncPlans = Build.Plans(local);
        if (args[0] == "test-sync") Console.WriteLine(SyncChecks.Run(syncPlans));
        else Sync.Run(syncPlans, args.Skip(3), args[0] == "check-sync");
        return 0;
    }
    if (args.Length < 5) throw new ArgumentException("Run the PowerShell entry point in the repository.");
    var context = new BuildContext(args[1], args[2], args[3], bool.Parse(args[4]));
    if (context.Commit.Length is not (40 or 64) || !context.Commit.All(char.IsAsciiHexDigit))
        throw new ArgumentException("Expected a full Git commit.");
    var plans = Build.Plans(context);
    const string drivers = "drivers";
    string target = Files.Artifact(drivers);
    if (Directory.Exists("artifacts")) Files.NoLink(Path.GetFullPath("artifacts"));
    switch (args[0])
    {
        case "bundle":
            string packages = Files.Artifact(args[5]);
            Build.CheckPackages(plans, packages);
            string stage = Files.Artifact(".stage-" + Guid.NewGuid().ToString("N"));
            Build.Write(plans, stage);
            string packageTarget = Files.Artifact("packages");
            string? previousPackages = null;
            if (Directory.Exists(packageTarget))
            {
                Files.NoLink(packageTarget);
                foreach (var item in Directory.EnumerateFileSystemEntries(packageTarget))
                {
                    Files.NoLink(item);
                    if (!File.Exists(item) || !Path.GetFileName(item).StartsWith("DBI.Drivers.", StringComparison.Ordinal) ||
                        Path.GetExtension(item) is not (".nupkg" or ".snupkg"))
                        throw new IOException("Unexpected existing artifacts/packages content. Prior output left intact.");
                }
                previousPackages = Files.Artifact("previous-packages-" + Guid.NewGuid().ToString("N"));
            }
            string? backup = null;
            if (Directory.Exists(target))
            {
                Files.NoLink(target);
                foreach (string directory in Directory.EnumerateFileSystemEntries(target))
                {
                    Files.NoLink(directory);
                    if (!File.Exists(Path.Combine(directory, "manifest.json")))
                        throw new InvalidDataException("Existing artifacts/drivers contains non-bundle files. Prior output left intact.");
                }
                backup = Files.Artifact("previous-drivers-" + Guid.NewGuid().ToString("N"));
                Directory.Move(target, backup);
            }
            try
            {
                if (previousPackages != null) Directory.Move(packageTarget, previousPackages);
                Directory.Move(packages, packageTarget);
                Directory.Move(stage, target);
            }
            catch
            {
                if (Directory.Exists(packageTarget) && !Directory.Exists(packages)) Directory.Move(packageTarget, packages);
                if (previousPackages != null && Directory.Exists(previousPackages)) Directory.Move(previousPackages, packageTarget);
                if (backup != null && !Directory.Exists(target)) Directory.Move(backup, target);
                throw;
            }
            Console.WriteLine($"Release DLLs: {target}");
            Console.WriteLine($"Verified NuGet packages: {packageTarget}");
            if (backup != null) Console.WriteLine($"Previous bundles retained at {backup}");
            if (previousPackages != null) Console.WriteLine($"Previous packages retained at {previousPackages}");
            break;
        case "verify":
            Build.Verify(plans, target);
            Build.CheckPackages(plans, Files.Artifact("packages"));
            break;
        case "test":
            BundleChecks.Run(plans);
            break;
        default:
            throw new ArgumentException("Unknown command.");
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Driver bundle failed: {ex.Message}");
    return 1;
}
