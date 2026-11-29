using System.Numerics;

namespace CallOfSlop;

public static partial class SelfTest
{
    /// <summary>
    /// "Rover floor route" (Sean's crash, 2026-11-29: "Destination is too short" in RoverFloor.Route): a drive from a rover that isn't
    /// parked hands Route a span of MaxWay + 1, and a route with more corners than the cache's MaxWay slots overflowed the copy into
    /// the cache. A bay of fitted walls with gaps at alternate ends makes a small rover snake, and Route is asked with a long span,
    /// twice (search, then the cached route), and with MaxWay exactly: never more than MaxWay waypoints, b last, no throw.
    /// </summary>
    private static void CheckRoverFloorRoute()
    {
        var walls = new List<Vector4>();
        for (var z = -15f; z <= 15f; z += 5f)
        {
            var left = ((int)((z + 15f) / 5f) & 1) == 0;
            walls.Add(left ? new Vector4(-20f, z - 0.2f, 13f, z + 0.2f) : new Vector4(-13f, z - 0.2f, 20f, z + 0.2f));
        }
        var j = new StationJob
        {
            StepFoot = walls.ToArray(),
            PartOf = new int[walls.Count],
            StepHi = new float[walls.Count],
            StepLo = new float[walls.Count],
            Fitted = (ushort)walls.Count,
        };
        var floor = new RoverFloor();
        floor.Make(j, 20f, 20f);
        Vector2 a = new(0f, -19f), b = new(0f, 19f);
        foreach (var room in new[] { RoverFloor.MaxWay + 1, 16, RoverFloor.MaxWay + 1, RoverFloor.MaxWay, 1 })
        {
            var way = new Vector2[room];
            int n;
            try
            {
                n = floor.Route(1, a, b, way);
            }
            catch (Exception ex)
            {
                Fail($"rover floor route: Route with room for {room} threw {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            if (n < 1 || n > Math.Min(room, RoverFloor.MaxWay) || way[n - 1] != b)
                Fail($"rover floor route: room {room} gave {n} waypoints (want 1..{Math.Min(room, RoverFloor.MaxWay)}, ending at b)");
            else
                Line($"rover floor route: room {room}: {n} waypoints");
        }
    }
}
