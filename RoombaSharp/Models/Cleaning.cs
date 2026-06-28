namespace RoombaSharp.Models;

/// <summary>The set of fire-and-forget command verbs the robot accepts on its cmd topic.</summary>
public static class RoombaCommands
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "start", "pause", "stop", "resume", "dock", "find", "evac", "reset", "train",
    };

    public static bool IsValid(string verb) => Allowed.Contains(verb);
}

/// <summary>A keep-out (type 1) or no-mop (type 6) zone. Corners = [x1,y1,x2,y2,x3,y3,x4,y4] in metres.</summary>
public sealed record ZoneInput(string? Id, int Type, double[] Corners);

/// <summary>Cleaning mode for a start command, mapped to the protocol's operatingMode bitmask.</summary>
public enum CleanMode
{
    Vacuum,      // operatingMode 2
    VacuumMop,   // operatingMode 6 (vac bit | mop bit)
    Mop,         // operatingMode 4 (mop bit only) — inferred from the bitmask, verified live
}

/// <summary>Parsing helpers for the wire-level clean-mode strings (vac / vacmop / mop).</summary>
public static class CleanModes
{
    public static bool TryParse(string? value, out CleanMode mode)
    {
        mode = (value ?? "vac").Trim().ToLowerInvariant() switch
        {
            "" or "vac" or "vacuum" => CleanMode.Vacuum,
            "vacmop" or "vac+mop" or "both" => CleanMode.VacuumMop,
            "mop" => CleanMode.Mop,
            _ => (CleanMode)(-1),
        };
        return (int)mode >= 0;
    }

    /// <summary>Parse, falling back to Vacuum for anything unrecognized.</summary>
    public static CleanMode ParseOrVacuum(string? value) => TryParse(value, out var m) ? m : CleanMode.Vacuum;
}

/// <summary>Options for a start command: which mode, how wet, and (optionally) which rooms.</summary>
public sealed record StartOptions
{
    public CleanMode Mode { get; init; } = CleanMode.Vacuum;

    /// <summary>Pad wetness 1 (eco) – 3 (max). Only applies when the mode includes mopping.</summary>
    public int Wetness { get; init; } = 2;

    /// <summary>Persistent map id for room-targeted cleaning (null = whole-house).</summary>
    public string? PmapId { get; init; }

    /// <summary>Region (room) ids to clean. Empty/null = whole-house.</summary>
    public string[]? Regions { get; init; }

    public bool HasRooms => PmapId is not null && Regions is { Length: > 0 };

    public int OperatingMode => Mode switch
    {
        CleanMode.Vacuum => 2,
        CleanMode.Mop => 4,
        CleanMode.VacuumMop => 6,
        _ => 2,
    };

    public bool IncludesMop => Mode is CleanMode.Mop or CleanMode.VacuumMop;

    public int ClampedWetness => Math.Clamp(Wetness, 1, 3);
}
