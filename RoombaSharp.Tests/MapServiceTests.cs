using System.Text.Json.Nodes;
using RoombaSharp.Models;
using RoombaSharp.Services;
using Xunit;

namespace RoombaSharp.Tests;

public class MapServiceTests
{
    // ---- Edit-command wire format (cloud-side p2maps edit protocol) ----

    [Fact]
    public void SetZones_wire_format_is_count_first()
    {
        // The leading element of `virwall` is the ZONE COUNT, not a zone. This has been
        // verified live and repeatedly mis-flagged as a bug; this test pins it so a future
        // "cleanup" that drops the count breaks loudly instead of silently corrupting POSTs.
        ZoneInput[] zones =
        [
            new(null, 1, [0, 0, 1, 0, 1, 1, 0, 1]),   // keep-out, auto id
            new("z9", 6, [2, 2, 3, 2, 3, 3, 2, 3]),   // no-mop, explicit id
        ];

        var virwall = MapService.BuildSetZonesBody(zones)["edit_cmd"]!["params"]!["virwall"]!.AsArray();

        Assert.Equal(2, virwall[0]!.GetValue<int>());          // count first
        var z0 = virwall[1]!.AsArray();
        Assert.Equal("100", z0[0]!.GetValue<string>());        // auto id starts at 100
        Assert.Equal(1, z0[1]!.GetValue<int>());               // type
        Assert.Equal(8, z0.Count - 2);                         // 8 corner values
        Assert.Equal(0.0, z0[2]!.GetValue<double>());
        var z1 = virwall[2]!.AsArray();
        Assert.Equal("z9", z1[0]!.GetValue<string>());         // explicit id preserved
        Assert.Equal(6, z1[1]!.GetValue<int>());
    }

    [Fact]
    public void SetZones_empty_clears_with_zero_count()
    {
        var virwall = MapService.BuildSetZonesBody([])["edit_cmd"]!["params"]!["virwall"]!.AsArray();
        Assert.Single(virwall);
        Assert.Equal(0, virwall[0]!.GetValue<int>());
    }

    [Fact]
    public void Split_body_has_command_and_points()
    {
        var cmd = MapService.BuildSplitRoomBody("r1", [1, 2, 3, 4])["edit_cmd"]!.AsObject();
        Assert.Equal("split_room", cmd["command"]!.GetValue<string>());
        Assert.Equal("r1", cmd["params"]!["room_id"]!.GetValue<string>());
        var pts = cmd["params"]!["split_points"]!.AsArray();
        Assert.Equal([1.0, 2.0, 3.0, 4.0], pts.Select(p => p!.GetValue<double>()));
    }

    [Fact]
    public void Merge_body_lists_room_ids()
    {
        var cmd = MapService.BuildMergeRoomsBody(["a", "b", "c"])["edit_cmd"]!.AsObject();
        Assert.Equal("merge_rooms", cmd["command"]!.GetValue<string>());
        Assert.Equal(["a", "b", "c"], cmd["params"]!["room_ids"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public void Rename_body_sets_room_metadata()
    {
        var body = MapService.BuildRenameRoomBody("r7", "Den", "den");
        var cmd = body["edit_cmd"]!.AsObject();
        Assert.Equal("set_room_metadata", cmd["command"]!.GetValue<string>());
        Assert.Equal("r7", cmd["params"]!["room_id"]!.GetValue<string>());
        Assert.Equal("Den", cmd["params"]!["room_metadata"]!["name"]!.GetValue<string>());
        Assert.Equal("den", cmd["params"]!["room_metadata"]!["type"]!.GetValue<string>());
        Assert.Equal("link", body["response_type"]!.GetValue<string>());
    }

    // ---- Area math (shoelace) ----

    [Fact]
    public void InjectAreas_computes_polygon_area_in_square_metres()
    {
        // A 2m x 3m rectangle = 6 m².
        var rooms = JsonNode.Parse("""
        {
          "features": [
            { "properties": { "name": "Room" },
              "geometry": { "type": "Polygon",
                "coordinates": [[[0,0],[2,0],[2,3],[0,3],[0,0]]] } }
          ]
        }
        """)!;

        var total = MapService.InjectAreas(rooms);

        Assert.Equal(6.0, total, precision: 1);
        Assert.Equal(6.0, rooms["features"]![0]!["properties"]!["areaM2"]!.GetValue<double>(), precision: 1);
    }

    [Fact]
    public void InjectAreas_handles_missing_features_gracefully()
    {
        Assert.Equal(0.0, MapService.InjectAreas(JsonNode.Parse("""{ "type": "x" }""")));
        Assert.Equal(0.0, MapService.InjectAreas(null));
    }

    // ---- Region-id matching (duplicate names must not throw) ----

    [Fact]
    public void InjectRegionIds_tolerates_duplicate_room_names()
    {
        var rooms = JsonNode.Parse("""
        { "features": [
            { "properties": { "name": "Kitchen" } },
            { "properties": { "name": "Bedroom" } }
        ] }
        """)!;
        var regions = JsonNode.Parse("""
        [ { "id": "10", "name": "Kitchen" },
          { "id": "11", "name": "Bedroom" },
          { "id": "12", "name": "Bedroom" } ]
        """)!.AsArray();

        // A naive ToDictionary(name) would throw on the duplicate "Bedroom"; this must not.
        var ex = Record.Exception(() => MapService.InjectRegionIds(rooms, regions));
        Assert.Null(ex);

        Assert.Equal("10", rooms["features"]![0]!["properties"]!["id"]!.GetValue<string>());
        Assert.Equal("11", rooms["features"]![1]!["properties"]!["id"]!.GetValue<string>()); // first "Bedroom" wins
    }
}
