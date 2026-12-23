using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using DBI.Drivers.Core;

namespace DBI.Drivers.Fanuc;

/// <summary>Windows FOCAS2 Ethernet ABI. Loads only the explicitly selected, separately installed SDK.</summary>
internal sealed class FocasNativeSdk : IFocasSdk
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Ansi)]
    delegate short AllocateHandle([MarshalAs(UnmanagedType.LPStr)] string host, ushort port, int seconds, out ushort handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate short ReleaseHandle(ushort handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate short ReadRecord(ushort handle, IntPtr record);

    readonly AllocateHandle _allocate;
    readonly ReleaseHandle _free;
    readonly Dictionary<FocasFunction, ReadRecord> _readers = [];
    IntPtr _module;

    internal static string ValidatePath(string path)
    {
        if (!OperatingSystem.IsWindows() ||
            RuntimeInformation.ProcessArchitecture is not (Architecture.X86 or Architecture.X64))
            throw new PlatformNotSupportedException("FOCAS requires a Windows x86 or x64 process.");
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var file = Environment.Is64BitProcess ? "Fwlib64.dll" : "Fwlib32.dll";
        if (!Path.IsPathFullyQualified(path) || path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            !Path.GetFileName(path).Equals(file, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Specify a full local path to {file} for this process.", nameof(path));
        return Path.GetFullPath(path);
    }

    internal FocasNativeSdk(string validatedPath)
    {
        try
        {
            using var stream = File.OpenRead(validatedPath);
            using var image = new PEReader(stream);
            var headers = image.PEHeaders;
            if (!headers.IsDll || headers.CorHeader != null || headers.CoffHeader.Machine !=
                (Environment.Is64BitProcess ? Machine.Amd64 : Machine.I386))
                throw new BadImageFormatException();
            _module = NativeLibrary.Load(validatedPath, typeof(FocasNativeSdk).Assembly,
                DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
            _allocate = Export<AllocateHandle>("cnc_allclibhndl3");
            _free = Export<ReleaseHandle>("cnc_freelibhndl");
            foreach (var function in Enum.GetValues<FocasFunction>())
                _readers[function] = Export<ReadRecord>(FocasRecord.Layout(function).Name);
        }
        catch
        {
            Dispose();
            throw new PlcException(new(PlcErrorKind.Configuration,
                "Cannot load the selected FOCAS DLL. Check SDK installation, bitness and required exports."));
        }
    }

    T Export<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_module, name));

    public short Allocate(string host, ushort port, int timeoutSeconds, out ushort handle) =>
        _allocate(host, port, timeoutSeconds, out handle);

    public short Free(ushort handle) => _free(handle);

    public short Read(ushort handle, FocasFunction function, Span<byte> record)
    {
        if (record.Length != FocasRecord.Layout(function).Size) throw new ArgumentException("Incorrect FOCAS buffer size.");
        // Small fixed-size native records only. Leave headroom for the longer 15-series ODBST
        // even though the identity check disallows that controller.
        byte[] buffer = new byte[64];
        var memory = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var result = _readers[function](handle, memory.AddrOfPinnedObject());
            if (result == 0) buffer.AsSpan(0, record.Length).CopyTo(record);
            return result;
        }
        finally { memory.Free(); }
    }

    public void Dispose()
    {
        var module = Interlocked.Exchange(ref _module, IntPtr.Zero);
        if (module != IntPtr.Zero) NativeLibrary.Free(module);
    }
}
