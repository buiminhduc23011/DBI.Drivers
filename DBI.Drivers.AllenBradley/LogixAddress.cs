using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.EtherNetIP;

namespace DBI.Drivers.AllenBradley;

public static class LogixAddress
{
    public static CipPath Parse(string address, bool enableProgramTags = false)
    {
        if (string.IsNullOrEmpty(address) || address.Length > 256) throw PlcException.Address("Invalid Logix path.");
        var parts = address.Split('.');
        CipPath? path = null;
        int start = 0;
        if (parts[0].StartsWith("Program:", StringComparison.OrdinalIgnoreCase))
        {
            if (!enableProgramTags) throw PlcException.Unsupported("Program scope was not enabled.");
            if (parts.Length < 2) throw PlcException.Address("Missing program tag.");
            path = CipPath.Symbol("Program:" + Identifier(parts[0][8..]));
            start = 1;
        }
        for (int p = start; p < parts.Length; p++)
        {
            string part = parts[p];
            int bracket = part.IndexOf('[');
            string name = Identifier(bracket < 0 ? part : part[..bracket]);
            path = path == null ? CipPath.Symbol(name) : path.Member(name);
            if (bracket < 0) continue;
            if (!part.EndsWith(']')) throw PlcException.Address("Incomplete Logix array index.");
            var indices = part[(bracket + 1)..^1].Split(',');
            if (indices.Length > 3) throw PlcException.Address("Logix supports up to three array dimensions.");
            foreach (var index in indices)
            {
                if (index.Any(c => !char.IsAsciiDigit(c)) ||
                    !uint.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > int.MaxValue)
                    throw PlcException.Address("Invalid Logix array index.");
                path = path.Element(value);
            }
        }
        return path!;
    }

    static string Identifier(string name)
    {
        if (name.Length is < 1 or > 40 || char.IsAsciiDigit(name[0]) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') || name.EndsWith('_') ||
            name.Contains("__", StringComparison.Ordinal)) throw PlcException.Address("Invalid Logix identifier.");
        return name;
    }
}
