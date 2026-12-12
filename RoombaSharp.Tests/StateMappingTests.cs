using System.Text.Json.Nodes;
using RoombaSharp.Models;
using RoombaSharp.Mqtt;
using Xunit;

namespace RoombaSharp.Tests;

public class StateMappingTests
{
    [Theory]
    [InlineData("charge", "Charging")]
    [InlineData("run", "Cleaning")]
    [InlineData("pause", "Paused")]
    [InlineData("hmUsrDock", "Docking")]
    [InlineData("hmMidMsn", "Docking")]
    [InlineData("hmPostMsn", "Docking")]
    [InlineData("evac", "Emptying bin")]
    [InlineData("stop", "Idle")]
    [InlineData(null, "Unknown")]
    [InlineData("chargingerror", "Charging error")] // falls back through the phase label map
    public void DeriveStatus_maps_phase_to_status(string? phase, string expected)
    {
        Assert.Equal(expected, RoombaMqttClient.DeriveStatus(new RobotState { Phase = phase }));
    }

    [Fact]
    public void DeriveStatus_error_takes_precedence_over_phase()
    {
        Assert.Equal("Error", RoombaMqttClient.DeriveStatus(new RobotState { Phase = "run", ErrorCode = 6 }));
    }

    [Fact]
    public void Str_returns_strings_and_null_for_wrong_type_or_missing()
    {
        var o = new JsonObject { ["s"] = "hi", ["n"] = 42 };
        Assert.Equal("hi", RoombaMqttClient.Str(o, "s"));
        Assert.Null(RoombaMqttClient.Str(o, "n"));        // number is not a string
        Assert.Null(RoombaMqttClient.Str(o, "missing"));
        Assert.Null(RoombaMqttClient.Str(null, "s"));
    }

    [Fact]
    public void Int_returns_ints_and_null_for_wrong_type()
    {
        var o = new JsonObject { ["n"] = 42, ["s"] = "42" };
        Assert.Equal(42, RoombaMqttClient.Int(o, "n"));
        Assert.Null(RoombaMqttClient.Int(o, "s"));        // string "42" is not an int
        Assert.Null(RoombaMqttClient.Int(o, "missing"));
    }

    [Fact]
    public void Bool_returns_bools_and_null_for_wrong_type()
    {
        var o = new JsonObject { ["b"] = true, ["n"] = 1 };
        Assert.True(RoombaMqttClient.Bool(o, "b"));
        Assert.Null(RoombaMqttClient.Bool(o, "n"));        // 1 is not a bool
        Assert.Null(RoombaMqttClient.Bool(o, "missing"));
    }

    [Fact]
    public void RobotMaps_label_lookups()
    {
        Assert.Equal("Charging", RobotMaps.Phase["charge"]);
        Assert.Equal("Spot clean", RobotMaps.Cycle["spot"]);
        Assert.Equal("Bin full", RobotMaps.Error[34]);
        Assert.Equal("OK", RobotMaps.Error[0]);
    }

    [Fact]
    public void PickActiveMap_takes_the_map_changed_last_not_the_first_listed()
    {
        var maps = new[] { ("old", "260802T184531.160"), ("new", "261208T134531.306") };
        Assert.Equal(("new", "261208T134531.306"), RoombaMqttClient.PickActiveMap(maps, new HashSet<string>()));
    }

    [Fact]
    public void PickActiveMap_skips_maps_the_cloud_reported_missing()
    {
        var maps = new[] { ("a", "260802T184531.160"), ("b", "261208T134531.306") };
        Assert.Equal(("a", "260802T184531.160"), RoombaMqttClient.PickActiveMap(maps, new HashSet<string> { "b" }));
        Assert.Null(RoombaMqttClient.PickActiveMap(maps, new HashSet<string> { "a", "b" }));
        Assert.Null(RoombaMqttClient.PickActiveMap([], new HashSet<string>()));
    }
}
