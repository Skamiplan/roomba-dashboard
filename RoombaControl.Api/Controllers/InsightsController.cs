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
    public async Task<ContentHttpResult> History()
    {
        if (svc.Session is { } s)
        {
            try { return TypedResults.Content((await maps.GetMissionHistoryAsync(s)).ToJsonString(), "application/json"); }
            catch (Exception ex) { log.LogWarning(ex, "Mission history fetch failed; returning empty"); }
        }
        return TypedResults.Content("[]", "application/json");
    }

    /// <summary>Per-room clean scores (dirtiness).</summary>
    [HttpGet("scores")]
    public async Task<ContentHttpResult> Scores()
    {
        if (svc.Session is { } s && svc.ActivePmapId is { } pmap)
        {
            try { return TypedResults.Content((await maps.GetCleanScoresAsync(s, pmap)).ToJsonString(), "application/json"); }
            catch (Exception ex) { log.LogWarning(ex, "Clean-score fetch failed; returning empty"); }
        }
        return TypedResults.Content("[]", "application/json");
    }
}
