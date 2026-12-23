using System.Globalization;
using DBI.Drivers.Core;

namespace DBI.Drivers.Beckhoff;

/// <summary>Routes are managed outside this library. RouterPort is TCP loopback, TargetPort is an AMS port.</summary>
public sealed record BeckhoffOptions(string TargetNetId, int TargetPort, int RouterPort) : PlcSessionOptions
{
    public int MaxHandles { get; init; } = 256;
    public int MaxSubscriptions { get; init; } = 64;
    public int MaxSumCommands { get; init; } = 64;
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public override void Validate()
    {
        base.Validate();
        ArgumentNullException.ThrowIfNull(Clock);
        if (RouterPort is < 1 or > 65535 || TargetPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(TargetPort), "Invalid router or AMS port.");
        if (string.IsNullOrEmpty(TargetNetId) || TargetNetId.Length > 23 ||
            TargetNetId.Split('.') is not { Length: 6 } parts ||
            parts.Any(s => s.Length is < 1 or > 3 || s.Length > 1 && s[0] == '0' ||
                !s.All(char.IsAsciiDigit) || !byte.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _)) ||
            TargetNetId is "0.0.0.0.0.0" or "255.255.255.255.255.255")
            throw new ArgumentException("Specify an AMS Net ID with six decimal octets.", nameof(TargetNetId));
        if (MaxHandles is < 1 or > 1024 || MaxSubscriptions is < 1 or > 256 || MaxSumCommands is < 1 or > 256)
            throw new ArgumentException("Invalid ADS capacity.");
    }
}
