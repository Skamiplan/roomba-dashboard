namespace RoombaSharp.Mqtt;

/// <summary>
/// The line the robot has driven on this run, kept whole at a bounded size.
/// <para>
/// The list rides along in every state reply, so it cannot grow without end. When it is full it
/// is not cut at the old end (on a long run the start of the line would vanish while the robot
/// is still cleaning): every second point is dropped over the whole line, and from then on new
/// points are taken twice as far apart. A long run is drawn a little coarser, never shorter.
/// </para>
/// </summary>
public static class PathTrail
{
    /// <summary>How far (metres, |dx| + |dy|) a point must be from the last one to be kept, at the start of a run.</summary>
    public const double StartSpacing = 0.05;

    /// <summary>The most points the line holds; over this it is thinned to half.</summary>
    public const int MaxPoints = 6000;

    /// <summary>
    /// Adds a position to <paramref name="path"/> unless it is within <paramref name="spacing"/> of
    /// the last one. Thins the line and doubles <paramref name="spacing"/> when it is full. Set
    /// <paramref name="spacing"/> back to <see cref="StartSpacing"/> when the path is cleared.
    /// </summary>
    public static void Add(List<double[]> path, ref double spacing, double x, double y)
    {
        if (path.Count > 0 && Math.Abs(path[^1][0] - x) + Math.Abs(path[^1][1] - y) <= spacing)
        {
            return;
        }

        path.Add([x, y]);
        if (path.Count <= MaxPoints)
        {
            return;
        }

        // Full: keep the points at even places, which includes the first, and the newest one.
        var newest = path[^1];
        var kept = 0;
        for (var i = 0; i < path.Count; i += 2)
        {
            path[kept++] = path[i];
        }

        if (!ReferenceEquals(path[kept - 1], newest))
        {
            path[kept++] = newest;
        }

        path.RemoveRange(kept, path.Count - kept);
        spacing *= 2;
    }
}
