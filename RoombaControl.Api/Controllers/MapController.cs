using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RoombaSharp.Auth;
using RoombaControl.Api.Models;
using RoombaControl.Api.Mqtt;
using RoombaSharp.Services;

namespace RoombaControl.Api.Controllers;

/// <summary>The persistent map and its (cloud-side, instant) geometry edits.</summary>
[ApiController]
[Route("api/map")]
public sealed class MapController(RoombaService svc, MapService maps, IWebHostEnvironment env) : ControllerBase
{
    /// <summary>Active session + map ids, or null when the robot isn't connected yet.</summary>
    private (RobotSession Session, string Pmap)? Ready =>
        svc.Session is { } s && svc.ActivePmapId is { } pmap ? (s, pmap) : null;

    /// <summary>
    /// Serve the persistent map (rooms, floor plan, dock). Tries a LIVE fetch using the
    /// /v2/login STS credentials; falls back to the captured snapshot under MapData/.
    /// </summary>
    [HttpGet]
    public async Task<Results<ContentHttpResult, Ok<MapResponse>>> Get()
    {
        // The robot may list a map the cloud no longer has; each such answer moves the active
        // map on to the robot's next one (a handful of tries is more maps than a robot keeps).
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (svc.Session is not { } session || svc.ActivePmapId is not { } pmap || svc.ActivePmapvId is not { } pmapv)
            {
                break;
            }

            try
            {
                var live = await maps.GetMapAsync(session, pmap, pmapv);
                if (live is not null)
                {
                    return TypedResults.Content(live.ToJsonString(), "application/json");
                }

                break;
            }
            catch (MapNotFoundException)
            {
                if (!svc.MarkMapMissing(pmap))
                {
                    break;
                }
            }
        }

        // Fallback: captured snapshot files.
        var dir = Path.Combine(env.ContentRootPath, "MapData");
        JsonNode? Load(string f)
        {
            var p = Path.Combine(dir, f);
            return System.IO.File.Exists(p) ? JsonNode.Parse(System.IO.File.ReadAllText(p)) : null;
        }

        var rooms = Load("rooms.geojson");
        if (rooms is null)
        {
            return TypedResults.Ok(new MapResponse { Available = false });
        }

        var totalM2 = MapService.InjectAreas(rooms);
        return TypedResults.Ok(new MapResponse
        {
            Available = true,
            MapName = "Map",
            Source = "snapshot",
            AreaM2 = Math.Round(totalM2, 1),
            AreaSqft = (int)Math.Round(totalM2 * 10.7639),
            Rooms = rooms,
            FloorPlan = Load("floorPlan.geojson"),
            Dock = Load("dockPose.geojson"),
            FloorTypes = Load("floorTypes.geojson"),
        });
    }

    /// <summary>Rename a room / set its type.</summary>
    [HttpPost("rename")]
    public async Task<Results<Ok, ProblemHttpResult>> Rename([FromBody] RenameRoomRequest req)
    {
        if (Ready is not { } r)
        {
            return NotConnected();
        }

        var ok = await maps.RenameRoomAsync(r.Session, r.Pmap, req.RoomId, req.Name, req.Type ?? "unknown");
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Rename failed.", statusCode: 502);
    }

    /// <summary>Split a room into two along a cut line (cloud-side; returns instantly).</summary>
    [HttpPost("split")]
    public async Task<Results<Ok, BadRequest<ErrorResponse>, ProblemHttpResult>> Split([FromBody] SplitRoomRequest req)
    {
        if (Ready is not { } r)
        {
            return NotConnected();
        }

        if (string.IsNullOrWhiteSpace(req.RoomId) || req.SplitPoints is not { Length: 4 })
        {
            return TypedResults.BadRequest(new ErrorResponse("roomId and splitPoints [x1,y1,x2,y2] are required."));
        }

        var ok = await maps.SplitRoomAsync(r.Session, r.Pmap, req.RoomId, req.SplitPoints);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Split failed.", statusCode: 502);
    }

    /// <summary>Replace all keep-out / no-mop zones (full set). Empty list clears them.</summary>
    [HttpPost("zones")]
    public async Task<Results<Ok, BadRequest<ErrorResponse>, ProblemHttpResult>> Zones([FromBody] ZonesRequest req)
    {
        if (Ready is not { } r)
        {
            return NotConnected();
        }

        var zones = req.Zones ?? [];
        foreach (var z in zones)
        {
            if (z.Type is not (1 or 6) || z.Corners is not { Length: 8 })
            {
                return TypedResults.BadRequest(new ErrorResponse("Each zone needs type 1 (keep-out) or 6 (no-mop) and 8 corner values."));
            }
        }

        var ok = await maps.SetZonesAsync(r.Session, r.Pmap, zones);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Zone update failed.", statusCode: 502);
    }

    /// <summary>Merge two or more rooms into one.</summary>
    [HttpPost("merge")]
    public async Task<Results<Ok, BadRequest<ErrorResponse>, ProblemHttpResult>> Merge([FromBody] MergeRoomsRequest req)
    {
        if (Ready is not { } r)
        {
            return NotConnected();
        }

        if (req.RoomIds is not { Length: >= 2 })
        {
            return TypedResults.BadRequest(new ErrorResponse("Pick at least two rooms to merge."));
        }

        var ok = await maps.MergeRoomsAsync(r.Session, r.Pmap, req.RoomIds);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Merge failed.", statusCode: 502);
    }

    private static ProblemHttpResult NotConnected() => TypedResults.Problem("Not connected.", statusCode: 503);
}
