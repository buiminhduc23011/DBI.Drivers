namespace DriverBundle;

internal static class SyncChecks
{
    public static string Run(BundlePlan[] plans)
    {
        Directory.CreateDirectory("artifacts");
        Files.NoLink(Path.GetFullPath("artifacts"));
        string work = Files.Artifact("sync-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        int count = 0;
        string NewDirectory(string name, params string[] modules)
        {
            string folder = Path.Combine(work, name);
            Directory.CreateDirectory(folder);
            foreach (string module in modules)
                File.WriteAllText(Path.Combine(folder, $"DBI.Drivers.{module}.dll"), "old version");
            return folder;
        }
        static string Dll(string dir, string module) => Path.Combine(dir, $"DBI.Drivers.{module}.dll");

        void MustFail(string reason, bool check, params string[] paths)
        {
            var hashes = paths.SelectMany(p => Directory.GetFiles(p)).ToDictionary(p => p, Files.HashFile);
            try { Sync.Run(plans, paths, check); }
            catch (InvalidDataException ex) when (ex.Message.Contains(reason, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (file, hash) in hashes)
                    if (!File.Exists(file) || hash != Files.HashFile(file)) throw new IOException("Preflight changed a file.");
                count++;
                return;
            }
            throw new InvalidOperationException($"Should reject {reason}.");
        }

        string legacy = NewDirectory("legacy set", "Modbus", "Delta.PLC", "Omron", "Siemens");
        var sentinel = Path.Combine(legacy, "Unrelated.dll");
        File.WriteAllText(sentinel, "leave this");
        MustFail("Outdated DLL", true, legacy);
        MustFail("No DBI driver DLLs", false, legacy, NewDirectory("no drivers"));
        MustFail("Modbus.dll", false, legacy, NewDirectory("missing legacy", "Delta.PLC"));
        MustFail("McProtocol.dll", false, legacy, NewDirectory("mc", "Mitsubishi", "Core"));
        MustFail("Core.dll", false, legacy, NewDirectory("web", "FactoryIO"));
        MustFail("Modbus.Server.dll", false, legacy, NewDirectory("server", "FactoryIO.Modbus", "Modbus", "Modbus.Profiles", "Core"));
        MustFail("System.IO.Ports.dll", false, legacy, NewDirectory("ports", "Modbus", "Modbus.Profiles", "Core"));
        MustFail("Dependency conflict", false, legacy, NewDirectory("conflict", "OpcUa", "Beckhoff"));
        MustFail("MQTTnet.dll", true, NewDirectory("partial", "Mqtt", "Core"));

        string mqtt = NewDirectory("mqtt", "Mqtt", "Core");
        var external = Path.Combine(mqtt, "MQTTnet.dll");
        File.WriteAllText(external, "wrong version");
        MustFail("Dependency mismatch", false, legacy, mqtt);
        File.WriteAllBytes(external, plans.Single(p => p.Module == "Mqtt").Contents("MQTTnet.dll"));
        var before = Files.HashFile(external);

        if (OperatingSystem.IsWindows())
        {
            // Readers can hash this file, but replacing it fails. Already replaced DLLs must roll back.
            using var held = File.Open(Dll(mqtt, "Mqtt"), FileMode.Open, FileAccess.Read, FileShare.Read);
            bool failed = false;
            try { Sync.Run(plans, [legacy, mqtt], false); }
            catch (IOException) { failed = true; }
            catch (UnauthorizedAccessException) { failed = true; }
            if (!failed || Directory.GetFiles(legacy, "DBI.*.dll").Any(p => File.ReadAllText(p) != "old version"))
                throw new InvalidOperationException("Rollback did not preserve the old DLLs.");
            count++;
        }

        string modern = NewDirectory("mixed drivers", "Core", "FactoryIO", "McProtocol", "Mitsubishi");
        Sync.Run(plans, [legacy, mqtt, modern, modern], false);
        Sync.Run(plans, [legacy, mqtt, modern], true);
        if (File.ReadAllText(sentinel) != "leave this" || Files.HashFile(external) != before ||
            Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories).Any(p => !p.EndsWith(".dll")))
            throw new InvalidOperationException("Unexpected change in a test directory.");
        Console.WriteLine($"Verified {count} sync failure cases, update, recheck and unrelated files.");
        return work;
    }
}
