namespace RoombaSharp.Models;

/// <summary>
/// Frontend-facing snapshot of the robot, aggregated from the named AWS IoT shadows
/// (ro-currentstate, rw-settings, rw-constatus, rw-software). Field names mirror the
/// real telemetry captured from a Roomba Combo Max 705.
/// </summary>
public sealed class RobotState
{
    public string? Name { get; set; }
    public string? Model { get; set; }
    public string? Firmware { get; set; }

    /// <summary>True once the robot has reported anything since connect.</summary>
    public bool HasData { get; set; }

    /// <summary>Cloud connectivity reported by rw-constatus.</summary>
    public bool Connected { get; set; }

    public int? BatteryPct { get; set; }

    /// <summary>High-level status derived from phase/cycle: Charging, Cleaning, Paused, Docking, Idle, Error.</summary>
    public string Status { get; set; } = "Unknown";

    /// <summary>Raw cleanMissionStatus.phase (charge, run, stop, pause, hmUsrDock, ...).</summary>
    public string? Phase { get; set; }
    public string? PhaseLabel { get; set; }
    public string? Cycle { get; set; }
    public string? CycleLabel { get; set; }

    public int ErrorCode { get; set; }
    public string? ErrorLabel { get; set; }

    public bool BinPresent { get; set; }
    public bool TankPresent { get; set; }
    public string? DetectedPad { get; set; }

    public bool DockKnown { get; set; }
    public bool Docked { get; set; }

    /// <summary>Live robot pose while moving (x/y as reported by the robot, theta = heading).
    /// Null when the robot isn't reporting a position (e.g. docked).</summary>
    public double? PoseX { get; set; }
    public double? PoseY { get; set; }
    public double? PoseTheta { get; set; }
    public bool HasPose => PoseX.HasValue && PoseY.HasValue;

    /// <summary>Breadcrumb of where the robot has driven this mission ([x,y] in map metres).</summary>
    public double[][]? Path { get; set; }

    /// <summary>True once the robot has at least one saved persistent map.</summary>
    public bool HasMap { get; set; }
    public int MapCount { get; set; }

    public int? RuntimeMinutes { get; set; }
    public int? AreaSqFt { get; set; }

    // Selected settings (read-only for now)
    public int? SuctionLevel { get; set; }
    public int? Volume { get; set; }
    public bool? ChildLock { get; set; }
    public bool? CarpetBoost { get; set; }
    public int? PadWetness { get; set; }

    public long UpdatedAtUnix { get; set; }
}

/// <summary>Lookup tables ported from the reference controller.</summary>
public static class RobotMaps
{
    public static readonly IReadOnlyDictionary<string, string> Phase = new Dictionary<string, string>
    {
        ["charge"] = "Charging",
        ["run"] = "Cleaning",
        ["stop"] = "Idle",
        ["pause"] = "Paused",
        ["hmUsrDock"] = "Returning to dock",
        ["hmMidMsn"] = "Returning (mid-mission)",
        ["hmPostMsn"] = "Returning (post-mission)",
        ["evac"] = "Emptying bin",
        ["chargingerror"] = "Charging error",
    };

    public static readonly IReadOnlyDictionary<string, string> Cycle = new Dictionary<string, string>
    {
        ["none"] = "Idle",
        ["clean"] = "Standard clean",
        ["spot"] = "Spot clean",
        ["dock"] = "Docking",
        ["evac"] = "Bin empty",
        ["train"] = "Mapping run",
    };

    public static readonly IReadOnlyDictionary<int, string> Error = new Dictionary<int, string>
    {
        [0] = "OK",
        [1] = "Left wheel off floor",
        [2] = "Main brush stuck",
        [5] = "Right wheel off floor",
        [6] = "Cliff sensor",
        [8] = "Vacuum motor",
        [9] = "Bumper stuck",
        [11] = "Vacuum motor",
        [14] = "Bin missing",
        [15] = "Reboot required",
        [16] = "Bumped while docking",
        [17] = "Path blocked",
        [18] = "Docking failed",
        [34] = "Bin full",
        [46] = "Battery low",
        [66] = "Battery very low",
        [68] = "Lost, please relocate",
    };
}
