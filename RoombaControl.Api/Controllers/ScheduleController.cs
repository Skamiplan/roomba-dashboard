using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RoombaControl.Api.Models;
using RoombaControl.Api.Mqtt;
using RoombaSharp.Services;

namespace RoombaControl.Api.Controllers;

/// <summary>Cleaning routines (schedules) — read + full CRUD against the household API.</summary>
[ApiController]
[Route("api/schedule")]
public sealed class ScheduleController(RoombaService svc, ScheduleService sched, IConfiguration cfg) : ControllerBase
{
    // Auto-discovered at login; config key is an optional override (multi-household accounts).
    private string? HouseholdId => svc.Session?.HouseholdId ?? cfg["Roomba:HouseholdId"];

    [HttpGet]
    public async Task<Ok<ScheduleResponse>> Get()
    {
        if (svc.Session is not { } session || HouseholdId is not { Length: > 0 } hh)
        {
            return TypedResults.Ok(new ScheduleResponse(false, []));
        }

        try
        {
            var routines = await sched.GetRoutinesAsync(session, hh);
            return TypedResults.Ok(new ScheduleResponse(true, routines));
        }
        catch
        {
            return TypedResults.Ok(new ScheduleResponse(false, []));
        }
    }

    [HttpPost]
    public async Task<Results<Ok, ProblemHttpResult>> Create([FromBody] RoutineInput input)
    {
        if (svc.Session is not { } s || HouseholdId is not { Length: > 0 } hh)
        {
            return NotConnected();
        }

        var ok = await sched.CreateAsync(s, hh, input, svc.ActivePmapId, svc.ActivePmapvId);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Create failed.", statusCode: 502);
    }

    [HttpPut("{id}")]
    public async Task<Results<Ok, ProblemHttpResult>> Update(string id, [FromBody] RoutineInput input)
    {
        if (svc.Session is not { } s || HouseholdId is not { Length: > 0 } hh)
        {
            return NotConnected();
        }

        var ok = await sched.UpdateAsync(s, hh, id, input, svc.ActivePmapId, svc.ActivePmapvId);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Update failed.", statusCode: 502);
    }

    [HttpDelete("{id}")]
    public async Task<Results<Ok, ProblemHttpResult>> Delete(string id)
    {
        if (svc.Session is not { } s || HouseholdId is not { Length: > 0 } hh)
        {
            return NotConnected();
        }

        var ok = await sched.DeleteAsync(s, hh, id);
        if (ok)
        {
            return TypedResults.Ok();
        }

        return TypedResults.Problem("Delete failed.", statusCode: 502);
    }

    private static ProblemHttpResult NotConnected() => TypedResults.Problem("Not connected.", statusCode: 503);
}
