using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;

namespace SanitationCrew.Game;

/// <summary>
/// A walkable point just out of view (spec §5.2): rings 60-250 m from the centre, starting toward the nearest town and fanning out; inside the
/// loaded zones, not on screen, at least 40 m from every player character. Headless (no view): the farthest such point from the player's people.
/// </summary>
static class Spots
{
    const float MinRing = 600, MaxRing = 2500, RingStep = 100, AwayFromPlayers = 400;
    static readonly float[] Fan = [0, 20, -20, 40, -40, 60, -60, 90, -90, 120, -120, 150, -150, 180];

    internal static Vector2 Offscreen(World world, PopulationData data, Vector2 centre, Action<string> log)
    {
        var dir = TownDirection(data, centre);
        var players = PlayerPoints(world);
        Vector2? best = null; float bestScore = -1;
        for (float r = MinRing; r <= MaxRing; r += RingStep)
            foreach (float deg in Fan)
            {
                var p = centre + Rotate(dir, deg * MathF.PI / 180) * r;
                if (!Usable(world, p, players, out var spot)) continue;
                if (world.View is not null) return spot;
                float score = players.Count == 0 ? r : players.Min(q => Vector2.Distance(q, spot));
                if (score > bestScore) (best, bestScore) = (spot, score);
            }
        if (best is { } b) return b;
        log("no off-screen spot found: the crew comes from the call point");
        return centre;
    }

    /// <summary>Whether the exit/spawn point is still hidden and clear of the player's people.</summary>
    internal static bool StillHidden(World world, Vector2 p) => Hidden(world, p) && PlayerPoints(world).All(q => Vector2.Distance(q, p) >= AwayFromPlayers);

    static bool Usable(World world, Vector2 p, List<Vector2> players, out Vector2 spot)
    {
        spot = p;
        if (world.LoadedZones is { } zones && !zones.Contains(WorldLayout.ZoneOf(p.X, p.Y))) return false;
        if (!WalkableSpots.Nearest(world.Walkability, p, out spot, 128) || !world.Walkability.IsWalkable(spot.X, spot.Y)) return false;
        if (!Hidden(world, spot)) return false;
        var found = spot;   // an out parameter cannot be captured by the lambda
        return players.All(q => Vector2.Distance(q, found) >= AwayFromPlayers);
    }

    static bool Hidden(World world, Vector2 p) =>
        world.View is not { } v || !MedicalClock.OnScreen(v, new Vector3(p.X, world.Walkability.GroundHeight(p.X, p.Y), p.Y));

    internal static List<Vector2> PlayerPoints(World world)
    {
        var t = world.Characters; var list = new List<Vector2>();
        for (int i = 0; i < t.HighWater; i++)
            if (t.Next[i].Alive && t.Cold(i) is { IsPlayer: true }) list.Add(new Vector2(t.Next[i].Position.X, t.Next[i].Position.Z));
        return list;
    }

    static Vector2 TownDirection(PopulationData data, Vector2 centre)
    {
        Vector2? nearest = null; float d = float.MaxValue;
        foreach (var s in data.Sites)
        {
            var p = new Vector2(s.Position.X, s.Position.Z);
            float dd = Vector2.Distance(p, centre);
            if (dd > 1000 && dd < d) (nearest, d) = (p, dd);
        }
        return nearest is { } n ? Vector2.Normalize(n - centre) : Vector2.UnitX;
    }

    static Vector2 Rotate(Vector2 v, float a) => new(v.X * MathF.Cos(a) - v.Y * MathF.Sin(a), v.X * MathF.Sin(a) + v.Y * MathF.Cos(a));
}
