using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RoombaControl.Api.Mqtt;
using RoombaSharp.Services;

namespace RoombaControl.Api.Controllers;

/// <summary>Read-only cleaning insights: mission history and per-room clean scores.</summary>
[ApiController]
[Route("api")]
public sealed class InsightsController(RoombaService svc, MapService maps, ILogger<InsightsController> log) : ControllerBase
{
    /// <summary>Recent cleaning missions.</summary>
    [HttpGet("history")]
    public async Task<Results<ContentHttpResult, ProblemHttpResult>> History()
    {
        if (svc.Session is not { } s)
        {
            return TypedResults.Content("[]", "application/json"); // not connected yet — genuinely none
        }

        try
        {
            return TypedResults.Content((await maps.GetMissionHistoryAsync(s)).ToJsonString(), "application/json");
        }
        catch (Exception ex)
        {
            // A cloud/network failure is NOT "no missions" — surface it instead of a misleading empty 200.
            log.LogWarning(ex, "Mission history fetch failed");
            return TypedResults.Problem("Couldn't load mission history.", statusCode: 502);
        }
    }

    /// <summary>Per-room clean scores (dirtiness).</summary>
    [HttpGet("scores")]
    public async Task<Results<ContentHttpResult, ProblemHttpResult>> Scores()
    {
        if (svc.Session is not { } s || svc.ActivePmapId is not { } pmap)
        {
            return TypedResults.Content("[]", "application/json"); // not connected / no map — genuinely none
        }

        try
        {
            return TypedResults.Content((await maps.GetCleanScoresAsync(s, pmap)).ToJsonString(), "application/json");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Clean-score fetch failed");
            return TypedResults.Problem("Couldn't load clean scores.", statusCode: 502);
        }
    }
}
