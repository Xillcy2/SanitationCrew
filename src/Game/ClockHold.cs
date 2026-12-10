using Meitou.Simulation;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>
/// Anchored Before(StandardParts.Body) so its SlowWorld runs before the body system's: a reserved corpse's DiedTick is raised to at most 6 h ago
/// (the engine's own held-corpse rule, BodySystem.cs:468), so the 12 h decay cannot remove it mid-job. Never writes DiedTick &lt; 0 (research 01 §8.3).
/// </summary>
sealed class ClockHold : ITickSystem
{
    /// <summary>The corpses a unit is working on (written by the Director in its serial SlowWorld; cleared when a world's Director is made).</summary>
    internal static HashSet<CharacterId> Reserved { get; } = [];

    bool logged;

    public void SlowWorld(World world)
    {
        if (Reserved.Count == 0) return;
        try
        {
            long floor = world.Tick - Rules.HoldTicks(world.TickSeconds);
            var t = world.Characters;
            foreach (var id in Reserved)
                if (t.TryResolveNext(id, out int s) && t.Cold(s) is { DiedTick: >= 0 } c && c.DiedTick < floor) c.DiedTick = floor;
        }
        catch (Exception e)   // never into the engine: a body's clock not held this tick only risks its decay (counted as vanished)
        {
            if (!logged) { logged = true; SanitationCrewMod.LogError($"clock hold: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
