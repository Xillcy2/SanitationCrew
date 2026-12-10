using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;

namespace SanitationCrew.Game;

/// <summary>An engine walk at Run speed. The row must be in the character's repertoire (TaskStart.cs:156-157, 170): try the carriers' row, then the travel row.
/// On a game without <c>CharacterCold.Engaged</c> (0.22.2-nightly.20261123 on) a walk is a move order instead (<see cref="AiHold"/>), which holds the unit.</summary>
static class Walker
{
    static readonly TaskType[] Rows = [Tasks.TakeIntruderOutsideTown, Tasks.TravelToTargetPackage];

    internal static bool Walk(World world, int slot, Vector2 goal)
    {
#if MEITOU_MODERN
        if (AiHold.Orders && AiHold.Order(world, slot, new Vector3(goal.X, world.Walkability.GroundHeight(goal.X, goal.Y), goal.Y))) return true;
#endif
        return EngineWalk(world, slot, goal);
    }

    /// <summary>A walk to a point with its height (a body): the order takes the point as it is (a floor of a building), the engine walk its ground.</summary>
    internal static bool Walk(World world, int slot, Vector3 at)
    {
#if MEITOU_MODERN
        if (AiHold.Orders && AiHold.Order(world, slot, at)) return true;
#endif
        return EngineWalk(world, slot, new Vector2(at.X, at.Z));
    }

    /// <summary>The unit's walk ended (arrived or given up): its <c>WalkEnd</c>; on the move-order games also its order queue (<see cref="AiHold.WalkEnded"/>).</summary>
    internal static bool Ended(World world, int slot, CharacterCold c) =>
#if MEITOU_MODERN
        AiHold.WalkEnded(world, slot, c);
#else
        c.WalkEnd != WalkEnd.None;
#endif

    static bool EngineWalk(World world, int slot, Vector2 goal)
    {
        foreach (var row in Rows)
            if (TaskStart.Walk(world, slot, goal, SpeedMode.Run, row, TaskSource.Goal) == StartResult.Started) return true;
        return false;
    }
}
