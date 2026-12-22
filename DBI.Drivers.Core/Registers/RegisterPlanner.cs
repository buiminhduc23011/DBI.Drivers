namespace DBI.Drivers.Core.Registers;

/// <summary>Area includes any bank or station. Stride is 16 for word access to a bit device.</summary>
public readonly record struct RegisterLocation(string Area, int Start, bool Bits, int Stride = 1);

internal sealed record RegisterSlice(int Index, RegisterLocation Location, int Units);
internal sealed record RegisterChunk(RegisterLocation Location, int Count, List<RegisterSlice> Slices);

internal static class RegisterPlanner
{
    public const int MaxTags = 1024;
    public const int MaxUnits = 65536;
    const int MaxRequests = 256;

    public static List<RegisterChunk> Plan(List<RegisterSlice> items, Func<RegisterLocation, int> limit)
    {
        var chunks = new List<RegisterChunk>();
        foreach (var group in items.GroupBy(x => (x.Location.Area, x.Location.Bits, x.Location.Stride,
                     Phase: x.Location.Start % x.Location.Stride)))
        {
            var ordered = group.OrderBy(x => x.Location.Start).ToArray();
            int stride = group.Key.Stride;
            int i = 0;
            while (i < ordered.Length)
            {
                int first = i;
                var head = ordered[i].Location;
                long end = head.Start;
                // The half-open union ends as soon as there is even one unrequested unit.
                while (i < ordered.Length && ordered[i].Location.Start <= end)
                {
                    var slice = ordered[i++];
                    end = Math.Max(end, slice.Location.Start + (long)slice.Units * stride);
                }
                int max = limit(head);
                if (max <= 0) throw PlcException.Unsupported("Invalid read limit.");
                for (long start = head.Start; start < end; start += (long)max * stride)
                {
                    if (chunks.Count == MaxRequests) throw PlcException.Capacity("Too many read requests.");
                    int count = (int)Math.Min(max, (end - start) / stride);
                    var overlaps = new List<RegisterSlice>();
                    for (int j = first; j < i && ordered[j].Location.Start < start + (long)count * stride; j++)
                    {
                        var item = ordered[j];
                        if (item.Location.Start + (long)item.Units * stride > start) overlaps.Add(item);
                    }
                    chunks.Add(new(head with { Start = checked((int)start) }, count, overlaps));
                }
            }
        }
        return chunks;
    }
}
