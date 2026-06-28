using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json.Nodes;
using RoombaSharp.Auth;

namespace RoombaSharp.Services;

/// <summary>A cleaning routine, normalized from the household_schedules API.</summary>
public sealed record RoutineDto(
    string ScheduleId,
    string Name,
    bool Enabled,
    string Frequency,
    int Hour,
    int Minute,
    int[] Days,         // 0=Sun … 6=Sat
    string Mode,        // Vacuum / Vac+Mop / Mop / Smart
    int RoomCount,
    string[] RoomIds);

/// <summary>Create/edit input for a routine (from the dashboard).</summary>
public sealed record RoutineInput(
    string? Name,
    bool Enabled,
    int Hour,
    int Minute,
    int[] Days,
    string Mode,        // vac / vacmop / mop
    string[] RoomIds);

/// <summary>Reads cleaning routines from iRobot's /v1/households/{hh}/settings/schedule (SigV4).</summary>
public sealed class ScheduleService(HttpClient http, ILogger<ScheduleService> log)
{
    private readonly HttpClient _http = http;
    private readonly ILogger<ScheduleService> _log = log;

    public async Task<List<RoutineDto>> GetRoutinesAsync(RobotSession s, string householdId, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/households/{householdId}/settings/schedule";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("content-type", "application/json; charset=utf-8");
        await SigV4.SignAsync(req, s.AwsAccessKeyId, s.AwsSecretKey, s.AwsSessionToken, s.Region, ct: ct);

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var root = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))?.AsObject();

        var routines = new List<RoutineDto>();
        foreach (var hh in root?["household_schedules"]?.AsArray() ?? [])
        foreach (var sch in hh?["schedules"]?.AsArray() ?? [])
        {
            // Parse each schedule defensively: one malformed entry must not drop the whole list.
            try
            {
                if (sch?["options"]?.AsObject() is not { } o)
                {
                    continue;
                }

                var start = o["start"]?.AsObject();
                var regions = o["commands"]?[0]?["command"]?["regions"]?.AsArray();
                var opMode = Int(regions?.FirstOrDefault()?["params"]?.AsObject(), "operatingMode");
                var profile = (string?)o["commands"]?[0]?["command"]?["params"]?["profile"];

                routines.Add(new RoutineDto(
                    ScheduleId: (string?)sch["schedule_id"] ?? (string?)o["schedule_id"] ?? "",
                    Name: (string?)o["name"] ?? "Schedule",
                    Enabled: (bool?)o["enabled"] ?? true,
                    Frequency: (string?)o["frequency"] ?? "WEEKLY",
                    Hour: Int(start, "hour") ?? 0,
                    Minute: Int(start, "min") ?? 0,
                    Days: (start?["day"] as JsonArray)?
                        .Select(d => d is JsonValue v && v.TryGetValue<int>(out var i) ? (int?)i : null)
                        .Where(i => i is not null).Select(i => i!.Value).ToArray() ?? [],
                    Mode: ModeLabel(opMode, profile),
                    RoomCount: regions?.Count ?? 0,
                    RoomIds: regions?.Select(r => (string?)r?["region_id"] ?? "").Where(x => x != "").ToArray() ?? []));
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Skipping a malformed schedule entry");
            }
        }
        return routines;

        static int? Int(JsonObject? o, string k) =>
            o?[k] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    }

    public async Task<bool> CreateAsync(RobotSession s, string hh, RoutineInput input,
        string? pmapId, string? pmapvId, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/households/{hh}/settings/schedule";
        var body = new JsonObject { ["schedules"] = new JsonArray(
            new JsonObject { ["options"] = BuildOptions(input, s.Blid, pmapId, pmapvId) }) };
        return await SendAsync(HttpMethod.Post, url, s, body, ct);
    }

    public async Task<bool> UpdateAsync(RobotSession s, string hh, string scheduleId, RoutineInput input,
        string? pmapId, string? pmapvId, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/households/{hh}/settings/schedule/{scheduleId}";
        // PUT requires the schedule_id at the schedules-entry level (not just in the URL).
        var body = new JsonObject { ["schedules"] = new JsonArray(
            new JsonObject
            {
                ["options"] = BuildOptions(input, s.Blid, pmapId, pmapvId),
                ["schedule_id"] = scheduleId,
            }) };
        return await SendAsync(HttpMethod.Put, url, s, body, ct);
    }

    public async Task<bool> DeleteAsync(RobotSession s, string hh, string scheduleId, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/households/{hh}/settings/schedule/{scheduleId}";
        return await SendAsync(HttpMethod.Delete, url, s, null, ct);
    }

    private async Task<bool> SendAsync(HttpMethod method, string url, RobotSession s, JsonObject? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("content-type", "application/json; charset=utf-8");
        if (body is not null)
        {
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        await SigV4.SignAsync(req, s.AwsAccessKeyId, s.AwsSecretKey, s.AwsSessionToken, s.Region, ct: ct);
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            _log.LogWarning("Schedule {Method} -> {Status}: {Body}", method, (int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
        }

        return resp.IsSuccessStatusCode;
    }

    /// <summary>Builds the schedule "options" object in the exact shape the app sends.</summary>
    private static JsonObject BuildOptions(RoutineInput i, string blid, string? pmapId, string? pmapvId)
    {
        var opMode = i.Mode.ToLowerInvariant() switch { "mop" => 4, "vacmop" => 6, _ => 2 };
        var regions = new JsonArray();
        foreach (var rid in i.RoomIds)
        {
            regions.Add(new JsonObject
                            {
                                ["region_id"] = rid,
                                ["type"] = "rid",
                                ["params"] = new JsonObject
                                                 {
                                                     ["operatingMode"] = opMode,
                                                     ["suctionLevel"] = 2,
                                                     ["carpetBoost"] = true,
                                                     ["twoPass"] = false,
                                                 },
                            });
        }

        var command = new JsonObject
                          {
                              ["command"] = "start",
                              ["ordered"] = 1,
                              ["robot_id"] = blid,
                              ["params"] = new JsonObject { ["adaptive"] = true, ["profile"] = "smart" },
                          };
        if (pmapId is not null)
        {
            command["p2map_id"] = pmapId;
        }

        if (pmapvId is not null)
        {
            command["user_p2mapv_id"] = pmapvId;
        }

        if (regions.Count > 0)
        {
            command["regions"] = regions;
        }

        return new JsonObject
                   {
                       ["name"] = string.IsNullOrWhiteSpace(i.Name) ? "Schedule" : i.Name,
                       ["enabled"] = i.Enabled,
                       ["frequency"] = "WEEKLY",
                       ["robot_id"] = blid,
                       ["start"] = new JsonObject
                                       {
                                           ["hour"] = i.Hour,
                                           ["min"] = i.Minute,
                                           ["day"] = new JsonArray(i.Days.Select(d => JsonValue.Create(d)).ToArray()),
                                       },
                       ["commands"] = new JsonArray(new JsonObject { ["command"] = command }),
                   };
    }

    private static string ModeLabel(int? opMode, string? profile) => opMode switch
    {
        2 => "Vacuum",
        4 => "Mop",
        6 => "Vac+Mop",
        _ => profile == "smart" ? "Smart" : "Vacuum",
    };
}
