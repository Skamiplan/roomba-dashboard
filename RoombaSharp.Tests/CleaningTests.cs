using RoombaSharp.Models;
using Xunit;

namespace RoombaSharp.Tests;

public class CleaningTests
{
    [Theory]
    [InlineData(null, CleanMode.Vacuum)]
    [InlineData("", CleanMode.Vacuum)]
    [InlineData("vac", CleanMode.Vacuum)]
    [InlineData("vacuum", CleanMode.Vacuum)]
    [InlineData("VAC", CleanMode.Vacuum)]
    [InlineData("  vac  ", CleanMode.Vacuum)]
    [InlineData("vacmop", CleanMode.VacuumMop)]
    [InlineData("vac+mop", CleanMode.VacuumMop)]
    [InlineData("both", CleanMode.VacuumMop)]
    [InlineData("mop", CleanMode.Mop)]
    public void TryParse_accepts_known_aliases(string? input, CleanMode expected)
    {
        Assert.True(CleanModes.TryParse(input, out var mode));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData("scrub")]
    [InlineData("vacmopx")]
    [InlineData("123")]
    public void TryParse_rejects_unknown(string input)
    {
        Assert.False(CleanModes.TryParse(input, out _));
    }

    [Fact]
    public void ParseOrVacuum_falls_back_to_vacuum()
    {
        Assert.Equal(CleanMode.Vacuum, CleanModes.ParseOrVacuum("nonsense"));
        Assert.Equal(CleanMode.Mop, CleanModes.ParseOrVacuum("mop"));
    }

    [Theory]
    [InlineData(CleanMode.Vacuum, 2, false)]
    [InlineData(CleanMode.Mop, 4, true)]
    [InlineData(CleanMode.VacuumMop, 6, true)]
    public void StartOptions_maps_operating_mode_and_mop_flag(CleanMode mode, int opMode, bool includesMop)
    {
        var opts = new StartOptions { Mode = mode };
        Assert.Equal(opMode, opts.OperatingMode);
        Assert.Equal(includesMop, opts.IncludesMop);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(9, 3)]
    [InlineData(-5, 1)]
    public void StartOptions_clamps_wetness_to_1_3(int wetness, int expected)
    {
        Assert.Equal(expected, new StartOptions { Wetness = wetness }.ClampedWetness);
    }

    [Fact]
    public void HasRooms_requires_both_pmap_and_regions()
    {
        Assert.False(new StartOptions().HasRooms);
        Assert.False(new StartOptions { PmapId = "pm" }.HasRooms);
        Assert.False(new StartOptions { Regions = ["r1"] }.HasRooms);
        Assert.False(new StartOptions { PmapId = "pm", Regions = [] }.HasRooms);
        Assert.True(new StartOptions { PmapId = "pm", Regions = ["r1"] }.HasRooms);
    }

    [Theory]
    [InlineData("start", true)]
    [InlineData("DOCK", true)]
    [InlineData("train", true)]
    [InlineData("explode", false)]
    [InlineData("", false)]
    public void RoombaCommands_validates_against_allowlist(string verb, bool valid)
    {
        Assert.Equal(valid, RoombaCommands.IsValid(verb));
    }
}
