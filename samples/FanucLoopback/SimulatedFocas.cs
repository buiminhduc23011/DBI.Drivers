using DBI.Drivers.Fanuc;

namespace Samples.Fanuc;

/// <summary>Independent Windows record vectors. No vendor library or CNC connection.</summary>
internal sealed class SimulatedFocas : IFocasSdk
{
    readonly int _owner = Environment.CurrentManagedThreadId;
    bool _open;
    public int Reads { get; private set; }
    public bool Released { get; private set; }

    public short Allocate(string host, ushort port, int timeoutSeconds, out ushort handle)
    {
        CheckThread();
        if (host != "127.0.0.1" || port != 8193 || timeoutSeconds != 4 || _open) throw new InvalidOperationException();
        _open = true;
        handle = 0xBEEF;
        return 0;
    }

    public short Read(ushort handle, FocasFunction function, Span<byte> record)
    {
        CheckThread();
        if (!_open || handle != 0xBEEF) throw new InvalidOperationException();
        string hex = function switch
        {
            FocasFunction.SystemInfo => "020608002030204D41313233303030312033",
            FocasFunction.Status => "010000000100030001000000000000000000",
            FocasFunction.ActualFeed => "00000000B0040000",
            FocasFunction.ActualSpindle => "00000000A6090000",
            _ => throw new InvalidOperationException()
        };
        if (record.Length * 2 != hex.Length) throw new InvalidOperationException();
        Convert.FromHexString(hex).CopyTo(record);
        Reads++;
        return 0;
    }

    public short Free(ushort handle)
    {
        CheckThread();
        if (!_open || handle != 0xBEEF) throw new InvalidOperationException();
        _open = false;
        Released = true;
        return 0;
    }

    public void Dispose()
    {
        CheckThread();
        if (_open) throw new InvalidOperationException();
    }

    void CheckThread()
    {
        if (Environment.CurrentManagedThreadId != _owner) throw new InvalidOperationException();
    }
}
