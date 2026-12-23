using System.Runtime.InteropServices;
using DBI.Drivers.Core;
using DBI.Drivers.Fanuc;

// Optional ABI smoke test, executed only inside the isolated harness built by scripts/test-focas-abi.ps1.
if (args.Length != 1 || !OperatingSystem.IsWindows() || args[0] != RuntimeInformation.ProcessArchitecture.ToString())
    throw new InvalidOperationException("Use scripts/test-focas-abi.ps1 to build the test-only native fixture.");
string filename = Environment.Is64BitProcess ? "Fwlib64.dll" : "Fwlib32.dll";
string fixture = Path.Combine(AppContext.BaseDirectory, "test-only", filename);
var config = new FocasConfiguration("127.0.0.1", 8193, FocasModel.Series0iD, FocasMachine.Turning);
var module = NativeLibrary.Load(fixture);
try
{
    // Refuse to invoke the wrapper against any library lacking the fixture-only sentinel.
    var state = Marshal.GetDelegateForFunctionPointer<FixtureState>(NativeLibrary.GetExport(module, "dbi_test_state"));
    if (state() != 71000) throw new InvalidDataException("Invalid fixture identity.");
    await using var client = FocasClient.FromInstalledSdk(config, fixture);
    await client.ConnectAsync();
    if (client.SystemInfo != new FocasSystemInfo(config.Model, config.Machine, "A123", "0001", 2, 8))
        throw new InvalidDataException("ODBSYS");
    var values = await client.ReadManyAsync([
        new("run", "status.run", PlcDataType.Int16),
        new("edit", "status.edit", PlcDataType.Int16),
        new("s", "actual.spindle", PlcDataType.Int32),
        new("f", "actual.feed", PlcDataType.Int32)]);
    if (!values.IsGood || !values.Results.Select(r => r.Value).SequenceEqual(new object[] { (short)3, (short)24, 2470, -123456 }))
        throw new InvalidDataException("ODBST or ODBACT");
    var failed = await client.ReadAsync<int>(new("f", "actual.feed", PlcDataType.Int32));
    if (failed.Error is not FocasError { Status: -16 }) throw new InvalidDataException("Signed status.");
    await client.DisconnectAsync();
    if (state() != 71007) throw new InvalidDataException("Native thread, order or cleanup failure.");
    Console.WriteLine($"FOCAS fake SDK ABI OK on {RuntimeInformation.ProcessArchitecture} .NET {Environment.Version}");
}
finally { NativeLibrary.Free(module); }

[UnmanagedFunctionPointer(CallingConvention.Winapi)]
delegate int FixtureState();
