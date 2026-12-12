using Microsoft.Extensions.Logging;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using RoombaSharp.Auth;
using RoombaSharp.Models;

namespace RoombaSharp.Services;

/// <summary>
/// Fetches the persistent map (rooms + floor plan + dock GeoJSON) live from iRobot's
/// /v1/p2maps API using the AWS STS credentials from /v2/login (SigV4 signed), then
/// downloads + extracts the GeoJSON bundle. Results are cached briefly.
/// </summary>
/// <summary>The cloud said the requested map does not exist (deleted, or replaced by a new one).</summary>
public sealed class MapNotFoundException(string message) : HttpRequestException(message);

public sealed class MapService(HttpClient http, ILogger<MapService> log)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    private JsonObject? _cache;
    private string? _cacheKey;
    private DateTimeOffset _cacheAt;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <exception cref="MapNotFoundException">The cloud does not have this map.</exception>
    public async Task<JsonObject?> GetMapAsync(RobotSession s, string pmapId, string pmapvId, CancellationToken ct = default)
    {
        var key = $"{pmapId}/{pmapvId}";
        if (_cache is not null && _cacheKey == key && DateTimeOffset.UtcNow - _cacheAt < CacheFor)
        {
            return _cache;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_cache is not null && _cacheKey == key && DateTimeOffset.UtcNow - _cacheAt < CacheFor)
            {
                return _cache;
            }

            var baseUrl = $"{s.HttpBaseAuth}/v1/p2maps/{pmapId}/versions/{pmapvId}";

            // 1) version detail → region id/name/type list
            var version = await SignedGetJsonAsync(baseUrl, s, ct);
            var regionInfo = version?["geojson_details"]?["regions"]?.AsArray();

            // 2) geojson bundle → presigned S3 url
            var geo = await SignedGetJsonAsync($"{baseUrl}/geojson", s, ct);
            var mapUrl = (string?)geo?["map_url"];
            if (mapUrl is null)
            {
                return null;
            }

            // 3) download + extract the .tgz (no auth needed; url is presigned)
            var files = await DownloadBundleAsync(mapUrl, ct);

            var rooms = Parse(files.GetValueOrDefault("rooms.geojson"));
            InjectRegionIds(rooms, regionInfo);
            var totalM2 = InjectAreas(rooms);

            var result = new JsonObject
            {
                ["available"] = true,
                ["mapName"] = (string?)version?["geojson_details"]?["mapName"] ?? "Map",
                ["pmapId"] = pmapId,
                ["source"] = "live",
                ["areaM2"] = Math.Round(totalM2, 1),
                ["areaSqft"] = (int)Math.Round(totalM2 * SqftPerM2),
                ["rooms"] = rooms,
                ["floorPlan"] = Parse(files.GetValueOrDefault("floorPlan.geojson")),
                ["dock"] = Parse(files.GetValueOrDefault("dockPose.geojson")),
                ["floorTypes"] = Parse(files.GetValueOrDefault("floorTypes.geojson")),
                ["zones"] = Parse(files.GetValueOrDefault("policyZones.geojson")),
            };

            _cache = result;
            _cacheKey = key;
            _cacheAt = DateTimeOffset.UtcNow;
            log.LogInformation("Fetched live map {Key} ({Rooms} rooms)", key, rooms?["features"]?.AsArray().Count ?? 0);
            return result;
        }
        catch (MapNotFoundException)
        {
            throw; // not a hiccup: this map is gone, the caller should try another one
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Live map fetch failed");
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Rename a room and/or set its type (set_room_metadata edit command).</summary>
    public async Task<bool> RenameRoomAsync(RobotSession s, string pmapId, string roomId,
        string name, string type, CancellationToken ct = default)
    {
        return await EditAsync(s, pmapId, BuildRenameRoomBody(roomId, name, type), ct);
    }

    /// <summary>Merge two or more rooms into one (merge_rooms edit command).</summary>
    public async Task<bool> MergeRoomsAsync(RobotSession s, string pmapId, string[] roomIds, CancellationToken ct = default)
    {
        return await EditAsync(s, pmapId, BuildMergeRoomsBody(roomIds), ct);
    }

    /// <summary>Split one room into two along a cut line (split_room edit command).</summary>
    /// <param name="splitPoints">[x1,y1,x2,y2] in map metres; extend beyond the room to fully bisect.</param>
    public Task<bool> SplitRoomAsync(RobotSession s, string pmapId, string roomId, double[] splitPoints, CancellationToken ct = default)
    {
        return EditAsync(s, pmapId, BuildSplitRoomBody(roomId, splitPoints), ct);
    }

    /// <summary>
    /// Replace ALL keep-out / no-mop zones (set_virtual_wall edit command). This is a full
    /// replace: pass the complete desired set. type 1 = keep-out, type 6 = no-mop. Each zone's
    /// corners are [x1,y1,x2,y2,x3,y3,x4,y4] in map metres. Empty list clears all zones.
    /// </summary>
    public Task<bool> SetZonesAsync(RobotSession s, string pmapId, IReadOnlyList<ZoneInput> zones, CancellationToken ct = default)
    {
        return EditAsync(s, pmapId, BuildSetZonesBody(zones), ct);
    }

    // ---- Pure edit-command body builders (cloud-side p2maps edit protocol). ----
    // Extracted so the exact wire format is unit-testable without hitting the network.

    internal static JsonObject BuildRenameRoomBody(string roomId, string name, string type) => new()
    {
        ["edit_cmd"] = new JsonObject
        {
            ["command"] = "set_room_metadata",
            ["params"] = new JsonObject
            {
                ["room_id"] = roomId,
                ["room_metadata"] = new JsonObject { ["name"] = name, ["type"] = type },
            },
        },
        ["response_type"] = "link",
    };

    internal static JsonObject BuildMergeRoomsBody(IReadOnlyList<string> roomIds)
    {
        var ids = new JsonArray();
        foreach (var r in roomIds)
        {
            ids.Add(r);
        }

        return new JsonObject
        {
            ["edit_cmd"] = new JsonObject
            {
                ["command"] = "merge_rooms",
                ["params"] = new JsonObject { ["room_ids"] = ids },
            },
            ["response_type"] = "link",
        };
    }

    internal static JsonObject BuildSplitRoomBody(string roomId, double[] splitPoints)
    {
        var pts = new JsonArray();
        foreach (var p in splitPoints)
        {
            pts.Add(p);
        }

        return new JsonObject
        {
            ["edit_cmd"] = new JsonObject
            {
                ["command"] = "split_room",
                ["params"] = new JsonObject { ["room_id"] = roomId, ["split_points"] = pts },
            },
            ["response_type"] = "link",
        };
    }

    internal static JsonObject BuildSetZonesBody(IReadOnlyList<ZoneInput> zones)
    {
        // Wire format (captured from the app) is [count, zone1, zone2, …] — the leading
        // count IS intentional, not a bug. Verified live against the robot, and pinned by
        // MapServiceTests.SetZones_wire_format_is_count_first so it can't be "fixed" away.
        var virwall = new JsonArray { zones.Count };
        var nextId = 100;
        foreach (var z in zones)
        {
            var entry = new JsonArray { z.Id ?? (nextId++).ToString(), z.Type };
            foreach (var c in z.Corners)
            {
                entry.Add(c);
            }

            virwall.Add(entry);
        }

        return new JsonObject
        {
            ["edit_cmd"] = new JsonObject
            {
                ["command"] = "set_virtual_wall",
                ["params"] = new JsonObject { ["virwall"] = virwall },
            },
            ["response_type"] = "link",
        };
    }

    private async Task<bool> EditAsync(RobotSession s, string pmapId, JsonObject body, CancellationToken ct)
    {
        var url = $"{s.HttpBaseAuth}/v1/p2maps/{pmapId}/versions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        await SigV4.SignAsync(req, s.AwsAccessKeyId, s.AwsSecretKey, s.AwsSessionToken, s.Region, ct: ct);
        using var resp = await http.SendAsync(req, ct);
        if (resp.IsSuccessStatusCode)
        {
            // Invalidate under the same lock GetMapAsync uses so a concurrent reader sees the
            // clear promptly (memory barrier — matters on weak-memory ARM self-hosts). Use None:
            // the edit already succeeded, so a cancelled token must not turn this into a failure.
            await _lock.WaitAsync(CancellationToken.None);
            try { _cache = null; _cacheKey = null; } finally { _lock.Release(); }
            return true;
        }
        log.LogWarning("Map edit -> {Status}: {Body}", (int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
        return false;
    }

    /// <summary>Recent cleaning missions from /v1/{blid}/missionhistory, normalized.</summary>
    public async Task<JsonArray> GetMissionHistoryAsync(RobotSession s, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/{s.Blid}/missionhistory";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("content-type", "application/json; charset=utf-8");
        await SigV4.SignAsync(req, s.AwsAccessKeyId, s.AwsSecretKey, s.AwsSessionToken, s.Region, ct: ct);
        using var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var arr = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))?.AsArray() ?? [];

        var outp = new JsonArray();
        foreach (var node in arr)
        {
            if (node is not JsonObject m)
            {
                continue;
            }

            // oModeStats is keyed by the operating modes the mission used; a vac+mop run carries
            // both keys, so collapse them to vac / mop / vacmop instead of taking just the first.
            var om = m["oModeStats"]?.AsObject();
            var hasVac = om?.Any(kv => kv.Key.Contains("vac", StringComparison.OrdinalIgnoreCase)) ?? false;
            var hasMop = om?.Any(kv => kv.Key.Contains("mop", StringComparison.OrdinalIgnoreCase)) ?? false;
            var mode = hasVac && hasMop ? "vacmop" : hasMop ? "mop" : "vac";
            outp.Add(new JsonObject
            {
                ["missionId"] = (string?)m["missionId"],
                ["startTime"] = (long?)m["startTime"],
                ["durationMin"] = (int?)m["durationM"],
                ["runMin"] = (int?)m["runM"],
                ["sqft"] = (int?)m["sqft"],
                ["mode"] = mode,
                ["command"] = (string?)m["cmd"]?["command"],
                ["done"] = (string?)m["done"],
                ["initiator"] = (string?)m["initiator"],
            });
        }
        return outp;
    }

    /// <summary>Per-room clean scores (0–1, lower = dirtier) from the clean-score API.</summary>
    public async Task<JsonArray> GetCleanScoresAsync(RobotSession s, string pmapId, CancellationToken ct = default)
    {
        var url = $"{s.HttpBaseAuth}/v1/p2maps/clean-score?p2map_id={pmapId}";
        var json = await SignedGetJsonAsync(url, s, ct);
        var regions = json?["clean_scores"]?[0]?["regions"]?.AsArray();
        var result = new JsonArray();
        foreach (var r in regions ?? [])
        {
            if (r is null)
            {
                continue;
            }

            result.Add(new JsonObject
                           {
                               ["regionId"] = (string?)r["region_id"],
                               ["cleanScore"] = (double?)r["clean_score"],
                               ["highTraffic"] = (string?)r["high_traffic_enum"],
                           });
        }
        return result;
    }

    private async Task<JsonObject?> SignedGetJsonAsync(string url, RobotSession s, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("content-type", "application/json; charset=utf-8");
        await SigV4.SignAsync(req, s.AwsAccessKeyId, s.AwsSecretKey, s.AwsSessionToken, s.Region, ct: ct);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            // The cloud answers 400 with "AspenError.MapNotFound" for a map the robot still lists
            // but that no longer exists. Callers can then move on to the robot's next map.
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (text.Contains("MapNotFound", StringComparison.Ordinal))
            {
                throw new MapNotFoundException($"The cloud has no such map ({(int)resp.StatusCode}).");
            }
        }

        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))?.AsObject();
    }

    private async Task<Dictionary<string, string>> DownloadBundleAsync(string url, CancellationToken ct)
    {
        var bytes = await http.GetByteArrayAsync(url, ct);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        await using var tar = new TarReader(gz);
        while (await tar.GetNextEntryAsync(cancellationToken: ct) is { } entry)
        {
            if (entry.DataStream is null)
            {
                continue;
            }

            using var sr = new StreamReader(entry.DataStream);
            files[Path.GetFileName(entry.Name)] = await sr.ReadToEndAsync(ct);
        }
        return files;
    }

    private const double SqftPerM2 = 10.7639;

    private static JsonNode? Parse(string? json) => json is null ? null : JsonNode.Parse(json);

    /// <summary>
    /// Compute each room's floor area from its polygon (metres) via the shoelace formula,
    /// subtracting furniture/hole rings, and stamp areaM2/areaSqft onto its properties.
    /// Returns the total mapped area in m².
    /// </summary>
    public static double InjectAreas(JsonNode? rooms)
    {
        var total = 0.0;
        if (rooms?["features"]?.AsArray() is not { } feats)
        {
            return total;
        }

        foreach (var f in feats)
        {
            if (f?["properties"]?.AsObject() is not { } props)
            {
                continue;
            }

            var m2 = PolygonAreaM2(f["geometry"]);
            total += m2;
            props["areaM2"] = Math.Round(m2, 1);
            props["areaSqft"] = (int)Math.Round(m2 * SqftPerM2);
        }
        return total;
    }

    /// <summary>Area of a GeoJSON Polygon or MultiPolygon in m² (outer ring minus holes).</summary>
    private static double PolygonAreaM2(JsonNode? geometry)
    {
        if (geometry?["coordinates"]?.AsArray() is not { } coords)
        {
            return 0;
        }

        var type = (string?)geometry["type"];
        if (type == "MultiPolygon")
        {
            return coords.Sum(poly => PolygonRingsArea(poly?.AsArray()));
        }

        return PolygonRingsArea(coords);
    }

    private static double PolygonRingsArea(JsonArray? rings)
    {
        if (rings is null || rings.Count == 0)
        {
            return 0;
        }

        var area = 0.0;
        for (var i = 0; i < rings.Count; i++)
        {
            var ringArea = Shoelace(rings[i]?.AsArray());
            area += i == 0 ? ringArea : -ringArea; // ring 0 is the outer boundary; the rest are holes
        }
        return Math.Max(0, area);
    }

    private static double Shoelace(JsonArray? ring)
    {
        if (ring is null || ring.Count < 3)
        {
            return 0;
        }

        var sum = 0.0;
        for (var i = 0; i < ring.Count - 1; i++)
        {
            var a = ring[i]?.AsArray();
            var b = ring[i + 1]?.AsArray();
            if (a is null || b is null)
            {
                continue;
            }

            double x1 = (double)a[0]!, y1 = (double)a[1]!;
            double x2 = (double)b[0]!, y2 = (double)b[1]!;
            sum += x1 * y2 - x2 * y1;
        }
        return Math.Abs(sum) / 2.0;
    }

    /// <summary>Rooms GeoJSON lacks ids; match them to the version's region list by name.</summary>
    internal static void InjectRegionIds(JsonNode? rooms, JsonArray? regions)
    {
        if (rooms?["features"]?.AsArray() is not { } feats || regions is null)
        {
            return;
        }

        // First-wins by name — duplicate room names (two "Bedroom"s) must not throw and kill
        // the whole live-map fetch; positional fallback below covers any room left unmatched.
        var byName = regions
            .OfType<JsonObject>()
            .Where(r => r["name"] is not null)
            .GroupBy(r => (string)r["name"]!)
            .ToDictionary(g => g.Key, g => (string?)g.First()["id"]);
        for (var i = 0; i < feats.Count; i++)
        {
            if (feats[i]?["properties"]?.AsObject() is not { } props)
            {
                continue;
            }

            var name = (string?)props["name"];
            string? id = name is not null && byName.TryGetValue(name, out var v) ? v : null;
            id ??= i < regions.Count ? (string?)regions[i]?["id"] : null;
            if (id is not null)
            {
                props["id"] = id;
            }
        }
    }
}
