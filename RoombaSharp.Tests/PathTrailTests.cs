using RoombaSharp.Mqtt;
using Xunit;

namespace RoombaSharp.Tests;

public class PathTrailTests
{
    /// <summary>Drives back and forth in rows, one point every 5.1 cm, for <paramref name="points"/> points.</summary>
    private static (List<double[]> Path, double Spacing) Drive(int points)
    {
        var path = new List<double[]>();
        var spacing = PathTrail.StartSpacing;
        for (var i = 0; i < points; i++)
        {
            var row = i / 100;                       // 100 points to a row: 5.1 m
            var along = (row % 2 == 0 ? i % 100 : 99 - i % 100) * 0.051;
            PathTrail.Add(path, ref spacing, along, row * 0.25);
        }

        return (path, spacing);
    }

    [Fact]
    public void A_short_run_keeps_every_point()
    {
        var (path, spacing) = Drive(2500);
        Assert.Equal(2500, path.Count);
        Assert.Equal(PathTrail.StartSpacing, spacing);
    }

    [Fact]
    public void A_point_close_to_the_last_one_is_not_added()
    {
        var path = new List<double[]>();
        var spacing = PathTrail.StartSpacing;
        PathTrail.Add(path, ref spacing, 1.00, 1.00);
        PathTrail.Add(path, ref spacing, 1.02, 1.02); // 4 cm away in all
        PathTrail.Add(path, ref spacing, 1.04, 1.03); // 7 cm from the first
        Assert.Equal(2, path.Count);
    }

    [Theory]
    [InlineData(6001)]
    [InlineData(40_000)]   // about two kilometres of driving
    [InlineData(250_000)]
    public void A_long_run_keeps_its_start_and_its_end_and_stays_bounded(int points)
    {
        var (path, spacing) = Drive(points);

        Assert.InRange(path.Count, PathTrail.MaxPoints / 2, PathTrail.MaxPoints);
        Assert.True(spacing > PathTrail.StartSpacing);

        // the first point of the run is still the first point of the line
        Assert.Equal(0.0, path[0][0], 6);
        Assert.Equal(0.0, path[0][1], 6);

        // the line reaches the last row driven
        var lastRow = (points - 1) / 100 * 0.25;
        Assert.InRange(path[^1][1], lastRow - 0.25, lastRow);

        // and it covers the run from start to end: no row range is missing (rows are 0.25 m apart)
        for (var i = 1; i < path.Count; i++)
        {
            Assert.InRange(path[i][1] - path[i - 1][1], 0.0, 0.25 * 8);
        }
    }
}
