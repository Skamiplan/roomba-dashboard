using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RoombaSharp.Services;

namespace RoombaControl.Api.Models;

// HTTP response bodies the dashboard frontend actually reads. Command and map/schedule
// mutation endpoints return a body-less Ok/Accepted — the resulting live state arrives
// over SignalR — so only these GET and error shapes need a named type.

/// <summary>Error payload for 4xx responses. The frontend reads <c>error</c>.</summary>
public sealed record ErrorResponse(
    string Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyCollection<string>? Allowed = null);

/// <summary>Body of GET /api/health.</summary>
public sealed record HealthResponse(bool Connected, bool HasData);

/// <summary>Body of GET /api/schedule.</summary>
public sealed record ScheduleResponse(bool Available, IReadOnlyList<RoutineDto> Routines);

/// <summary>
/// Body of GET /api/map when served from the captured snapshot. Optional fields are
/// omitted when null, so the not-available case serializes as just {"available":false}.
/// (The live path streams the cloud GeoJSON verbatim as Content instead.)
/// </summary>
public sealed record MapResponse
{
    public bool Available { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MapName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? AreaM2 { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AreaSqft { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? Rooms { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? FloorPlan { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? Dock { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? FloorTypes { get; init; }
}
