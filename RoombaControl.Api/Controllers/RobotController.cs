using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RoombaControl.Api.Models;
using RoombaControl.Api.Mqtt;
using RoombaSharp.Models;

namespace RoombaControl.Api.Controllers;

/// <summary>Live status and direct control of the robot.</summary>
[ApiController]
[Route("api")]
public sealed class RobotController(RoombaService svc) : ControllerBase
{
    private static readonly string[] StartModes = ["vac", "vacmop", "mop"];

    // Runs a publish and turns a broker reject (PublishMessageAsync/SetSettingsAsync throw on a
    // failed PUBACK) into a clean 502 instead of a raw 500. Returns null on success.
    private static async Task<ProblemHttpResult?> TrySendAsync(Func<Task> send)
    {
        try
        {
            await send();
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: 502);
        }
    }

    [HttpGet("state")]
    public Ok<RobotState> GetState() => TypedResults.Ok(svc.State);

    [HttpGet("health")]
    public Ok<HealthResponse> GetHealth() =>
        TypedResults.Ok(new HealthResponse(svc.IsConnected, svc.State.HasData));

    [HttpPost("refresh")]
    public async Task<Accepted> Refresh()
    {
        await svc.RefreshAsync();
        return TypedResults.Accepted((string?)null);
    }

    [HttpPost("commands/{verb}")]
    public async Task<Results<Accepted, BadRequest<ErrorResponse>, ProblemHttpResult>> Command(string verb)
    {
        if (!RoombaCommands.IsValid(verb))
        {
            return TypedResults.BadRequest(new ErrorResponse($"Unknown command '{verb}'.", RoombaCommands.Allowed));
        }

        // The MQTT link drops for ~2-3s during the periodic token refresh; wait it out rather
        // than failing a command the user fired while the dashboard still shows "connected".
        if (!await svc.WaitUntilConnectedAsync(TimeSpan.FromSeconds(5), HttpContext.RequestAborted))
        {
            return TypedResults.Problem("Not connected to the robot.", statusCode: 503);
        }

        if (await TrySendAsync(() => svc.SendCommandAsync(verb.ToLowerInvariant())) is { } err)
        {
            return err;
        }

        return TypedResults.Accepted((string?)null);
    }

    /// <summary>Start a mission with an explicit cleaning mode (vac / vacmop / mop) and wetness.</summary>
    [HttpPost("start")]
    public async Task<Results<Accepted, BadRequest<ErrorResponse>, ProblemHttpResult>> Start([FromBody] StartRequest req)
    {
        // The MQTT link drops for ~2-3s during the periodic token refresh; wait it out rather
        // than failing a command the user fired while the dashboard still shows "connected".
        if (!await svc.WaitUntilConnectedAsync(TimeSpan.FromSeconds(5), HttpContext.RequestAborted))
        {
            return TypedResults.Problem("Not connected to the robot.", statusCode: 503);
        }

        if (!CleanModes.TryParse(req.Mode, out var mode))
        {
            return TypedResults.BadRequest(new ErrorResponse($"Unknown mode '{req.Mode}'.", StartModes));
        }

        // Room-targeting needs both pmapId and regions — reject a half-spec rather than
        // silently falling back to a whole-house clean the caller didn't ask for.
        if ((req.Regions is { Length: > 0 }) != (!string.IsNullOrEmpty(req.PmapId)))
        {
            return TypedResults.BadRequest(new ErrorResponse("Room-targeted clean requires both pmapId and regions; omit both for a whole-house clean."));
        }

        // Only the active map's version id is known, so a region clean for any other map would
        // silently run whole-house (version/map mismatch). Reject it instead.
        if (!string.IsNullOrEmpty(req.PmapId) && req.PmapId != svc.ActivePmapId)
        {
            return TypedResults.BadRequest(new ErrorResponse("Only the active map can be cleaned by room."));
        }

        var opts = new StartOptions { Mode = mode, Wetness = req.Wetness ?? 2, PmapId = req.PmapId, Regions = req.Regions };
        if (await TrySendAsync(() => svc.SendStartAsync(opts)) is { } err)
        {
            return err;
        }

        return TypedResults.Accepted((string?)null);
    }

    /// <summary>Spot clean: robot drives to a point and cleans the area around it (point_clean).</summary>
    [HttpPost("spot")]
    public async Task<Results<Accepted, ProblemHttpResult>> Spot([FromBody] SpotCleanRequest req)
    {
        // The MQTT link drops for ~2-3s during the periodic token refresh; wait it out rather
        // than failing a command the user fired while the dashboard still shows "connected".
        if (!await svc.WaitUntilConnectedAsync(TimeSpan.FromSeconds(5), HttpContext.RequestAborted))
        {
            return TypedResults.Problem("Not connected to the robot.", statusCode: 503);
        }

        // point_clean targets a spot on the active map; without one it would no-op on the robot.
        if (svc.ActivePmapId is null)
        {
            return TypedResults.Problem("No active map to spot-clean on.", statusCode: 409);
        }

        var mode = CleanModes.ParseOrVacuum(req.Mode);
        var opMode = mode == CleanMode.Mop ? 4 : mode == CleanMode.VacuumMop ? 6 : 2;
        if (await TrySendAsync(() => svc.SendPointCleanAsync(req.X, req.Y, opMode, heatedWater: mode != CleanMode.Vacuum)) is { } err)
        {
            return err;
        }

        return TypedResults.Accepted((string?)null);
    }

    /// <summary>Change persistent robot preferences (suction strength 1=Eco/2=Standard/3=Max, etc.).</summary>
    [HttpPost("settings")]
    public async Task<Results<Accepted, BadRequest<ErrorResponse>, ProblemHttpResult>> Settings([FromBody] SettingsRequest req)
    {
        // The MQTT link drops for ~2-3s during the periodic token refresh; wait it out rather
        // than failing a command the user fired while the dashboard still shows "connected".
        if (!await svc.WaitUntilConnectedAsync(TimeSpan.FromSeconds(5), HttpContext.RequestAborted))
        {
            return TypedResults.Problem("Not connected to the robot.", statusCode: 503);
        }

        var desired = new JsonObject();
        if (req.SuctionLevel is { } sl)
        {
            if (sl is < 1 or > 3)
            {
                return TypedResults.BadRequest(new ErrorResponse("suctionLevel must be 1 (Eco), 2 (Standard) or 3 (Max)."));
            }

            desired["suctionLevel"] = sl;
        }
        if (req.CarpetBoost is { } cb)
        {
            desired["carpetBoost"] = cb;
        }

        if (req.ChildLock is { } cl)
        {
            desired["childLock"] = cl;
        }

        if (desired.Count == 0)
        {
            return TypedResults.BadRequest(new ErrorResponse("No settings provided."));
        }

        if (await TrySendAsync(() => svc.SetSettingsAsync(desired)) is { } err)
        {
            return err;
        }

        return TypedResults.Accepted((string?)null);
    }
}
