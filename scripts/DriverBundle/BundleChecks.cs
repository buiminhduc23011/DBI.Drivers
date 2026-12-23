using System.IO.Compression;

namespace DriverBundle;

// Negative cases operate exclusively on newly created, disposable copies under artifacts.
internal static class BundleChecks
{
    public static void Run(BundlePlan[] plans)
    {
        var work = Files.Artifact("bundle-check-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(work, "drivers");
        Directory.CreateDirectory(work);
        Build.Write(plans, output);
        int count = 0;
        void Reject(Action operation, string detail)
        {
            try { operation(); }
            catch (InvalidDataException ex) when (ex.Message.Contains(detail, StringComparison.OrdinalIgnoreCase))
            {
                count++;
                return;
            }
            throw new InvalidOperationException($"Expected validation failure for {detail}.");
        }
        foreach (string relative in new[]
        {
            "Mitsubishi/DBI.Drivers.McProtocol.dll", "FactoryIO.Modbus/System.IO.Ports.dll",
            "Beckhoff/TwinCAT.Ads.dll", "Mqtt/manifest.json", "OpcUa/LICENSE.txt",
            "Siemens/licenses/Sharp7.1.1.84.txt"
        })
        {
            var path = Path.Combine(output, relative);
            var bytes = File.ReadAllBytes(path);
            File.Delete(path);
            Reject(() => Build.Verify(plans, output), Path.GetFileName(path));
            File.WriteAllBytes(path, [0xFA, 0x17]);
            Reject(() => Build.Verify(plans, output), Path.GetFileName(path));
            File.WriteAllBytes(path, bytes);
        }
        string extra = Path.Combine(output, "Fanuc", "Fwlib64.dll");
        File.WriteAllBytes(extra, [0x00]);
        Reject(() => Build.Verify(plans, output), "Fwlib64");
        File.Delete(extra);
        Build.Verify(plans, output);

        var a = plans.Single(p => p.Module == "Beckhoff");
        var b = plans.Single(p => p.Module == "OpcUa");
        const string colliding = "Microsoft.Extensions.Logging.Abstractions.dll";
        var other = b.Assets.Single(f => f.Name == colliding);
        Reject(() => a.Add(colliding, other.Kind, other.Owner, other.Version, other.SourceAsset,
            b.Contents(colliding), other.AssemblyVersion), colliding);

        var copy = Path.Combine(work, "packages");
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(Files.Artifact("packages")))
            File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        string packagePath = Directory.GetFiles(copy, "DBI.Drivers.Fanuc.*.nupkg").Single();
        using (var archive = ZipFile.Open(packagePath, ZipArchiveMode.Update))
            archive.CreateEntry("lib/net8.0/Fwlib64.dll");
        Reject(() => Build.CheckPackages(plans, copy), "Fwlib64");
        Console.WriteLine($"Verified {count} package and manifest failure cases.");
    }
}
