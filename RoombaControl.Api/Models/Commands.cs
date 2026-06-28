using RoombaSharp.Models;

namespace RoombaControl.Api.Models;

// HTTP request bodies for the dashboard's REST API. The protocol/domain types
// (StartOptions, CleanMode, ZoneInput, RoombaCommands, …) live in the RoombaSharp library.

/// <summary>Request body for POST /api/start. Optional pmapId+regions target specific rooms.</summary>
public sealed record StartRequest(string? Mode, int? Wetness, string? PmapId, string[]? Regions);

/// <summary>Map-edit request bodies.</summary>
public sealed record RenameRoomRequest(string RoomId, string Name, string? Type);
public sealed record MergeRoomsRequest(string[] RoomIds);

/// <summary>Request body for POST /api/settings — persistent robot preferences (all optional).</summary>
public sealed record SettingsRequest(int? SuctionLevel, bool? CarpetBoost, bool? ChildLock);

/// <summary>Split a room along a cut line. SplitPoints = [x1,y1,x2,y2] in map metres.</summary>
public sealed record SplitRoomRequest(string RoomId, double[] SplitPoints);

/// <summary>Spot clean around a point (point_clean). X/Y in map metres; Mode = vac/vacmop/mop.</summary>
public sealed record SpotCleanRequest(double X, double Y, string? Mode);

/// <summary>Full-replace set of all zones (set_virtual_wall). Empty = clear all.</summary>
public sealed record ZonesRequest(ZoneInput[] Zones);
