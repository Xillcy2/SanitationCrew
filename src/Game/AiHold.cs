#if MEITOU_MODERN
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Movement;

namespace SanitationCrew.Game;

/// <summary>
/// Keeps the game's AI off a crew unit while the Director walks it, on every modern game, found at run time (feature-detected, never by version):
/// <list type="bullet">
/// <item><c>CharacterCold.Engaged</c> (0.17.2 to 0.22.2-nightly.20261119.2): set once at the spawn, exactly as before; walks are the engine's
/// (<see cref="Walker"/>).</item>
/// <item>No Engaged, <c>World.GiveOrder</c> (0.22.2-nightly.20261123 on, which dropped Engaged): every walk is a move order through the game's one
/// order queue (<c>GiveOrder(id, TaskType.MoveCusOrdered, point: p)</c>, the replacement the game's docs/modding.md "Moving from the old hooks"
/// names). An order holds the character while it runs: its AI's act-outs, the engine's reactions and the plan steps' errands leave it alone
/// (<c>OrderStep.Ordered</c>), and a goal's walk could not replace it. The Director's own starts (a lift, a stop before the kneel) end the order as
/// any other start does, so nothing of it is left behind. Between walks the chooser has the unit, and the crew's lists (a faction with no AI
/// fallback, a squad with no package, races whose AI Goals are Self preservation and Heal my legs) leave it standing (14 Idleness).</item>
/// <item>Neither: the engine's walks with no hold (logged in the ready line).</item>
/// </list>
/// The classic build sets Engaged directly (every classic game has it).
/// </summary>
static class AiHold
{
    const TaskType MoveCusOrdered = TaskType.MoveCusOrdered;

    static readonly Action<CharacterCold, bool>? SetEngaged =
        typeof(CharacterCold).GetProperty("Engaged", BindingFlags.Instance | BindingFlags.Public)?.SetMethod is { } set
            ? set.CreateDelegate<Action<CharacterCold, bool>>() : null;

    /// <summary><c>(world, actor, point) =&gt; (int)world.GiveOrder(actor, MoveCusOrdered, point: point, every other parameter its default).Verdict</c>
    /// (0 = Run), or null when this game has no such method.</summary>
    static readonly Func<World, CharacterId, Vector3, int>? GiveMove = BindGiveMove();

    static Func<World, CharacterId, Vector3, int>? BindGiveMove()
    {
        try
        {
            foreach (var m in typeof(World).GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(m => m.Name == "GiveOrder"))
            {
                var ps = m.GetParameters();
                if (ps.Length < 3 || ps[0].ParameterType != typeof(CharacterId) || ps[1].ParameterType != typeof(TaskType)) continue;
                int point = Array.FindIndex(ps, p => p.ParameterType == typeof(Vector3));
                if (point < 2 || ps.Where((p, i) => i >= 2 && i != point).Any(p => !p.IsOptional)) continue;
                if (m.ReturnType.GetProperty("Verdict") is not { } verdict) continue;
                var world = Expression.Parameter(typeof(World), "world");
                var actor = Expression.Parameter(typeof(CharacterId), "actor");
                var at = Expression.Parameter(typeof(Vector3), "point");
                var args = ps.Select((p, i) => i == 0 ? actor : i == 1 ? Expression.Constant(MoveCusOrdered) : i == point ? (Expression)at : Default(p)).ToArray();
                var call = Expression.Property(Expression.Call(world, m, args), verdict);
                return Expression.Lambda<Func<World, CharacterId, Vector3, int>>(Expression.Convert(call, typeof(int)), world, actor, at).Compile();
            }
        }
        catch (Exception e) { SanitationCrewMod.LogError($"move orders unavailable: {e.GetBaseException().Message}"); }
        return null;
    }

    /// <summary>An optional parameter's default as an expression (a null default of a value type is its default value; an enum's comes as its number).</summary>
    static Expression Default(ParameterInfo p)
    {
        object? v = p.HasDefaultValue ? p.DefaultValue : null;
        if (v is null || v is DBNull || v == Missing.Value) return Expression.Default(p.ParameterType);
        var type = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        if (type.IsEnum && v.GetType() != type) v = Enum.ToObject(type, v);
        return Expression.Convert(Expression.Constant(v, type), p.ParameterType);
    }

    /// <summary><c>PlayerOrders.Holds(world, slot)</c> (0.22.2-nightly.20261123 on): the character holds an order (running, waiting or queued).</summary>
    static readonly Func<World, int, bool>? HoldsOrder = BindHoldsOrder();

    static Func<World, int, bool>? BindHoldsOrder()
    {
        try
        {
            var m = typeof(World).Assembly.GetType("Meitou.Simulation.Player.PlayerOrders")?.GetMethod("Holds", BindingFlags.Static | BindingFlags.Public, null,
                [typeof(World), typeof(int)], null);
            return m is not null && m.ReturnType == typeof(bool) ? m.CreateDelegate<Func<World, int, bool>>() : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The unit's walk is over (arrived, or given up), standing: an engine walk leaves <c>WalkEnd</c> set; a move order leaves the queue when its walk
    /// arrives or finds no way (<c>PlayerOrders.Arrived</c> / <c>WalkFailed</c>) and the chooser's routine that takes the unit back stands it, which
    /// clears WalkEnd, so on the order games the empty queue tells it.
    /// </summary>
    internal static bool WalkEnded(World world, int slot, CharacterCold c) =>
        c.WalkEnd != WalkEnd.None || Orders && HoldsOrder is { } holds && !holds(world, slot);

    /// <summary>Which hold this game gives (the ready line).</summary>
    internal static string Mode => SetEngaged is not null ? "AI hold: Engaged" : GiveMove is not null ? "AI hold: move orders" : "AI hold: none (engine walks)";

    /// <summary>Walks are move orders on this game (no Engaged, GiveOrder found).</summary>
    internal static bool Orders => SetEngaged is null && GiveMove is not null;

    /// <summary>At the spawn: the unit's AI leaves it alone (Engaged, where the game has it; on the order games the orders hold it).</summary>
    internal static void Hold(CharacterCold c) => SetEngaged?.Invoke(c, true);

    static bool loggedRefusal;

    /// <summary>A move order to <paramref name="at"/> (<see cref="Orders"/> games only). False when the game did not run it (the caller then walks
    /// the engine's way); logged once.</summary>
    internal static bool Order(World world, int slot, Vector3 at)
    {
        if (GiveMove is null) return false;
        int verdict = GiveMove(world, world.Characters.IdOf(slot), at);
        if (verdict == 0) return true;
        if (!loggedRefusal) { loggedRefusal = true; SanitationCrewMod.Log($"a unit's move order did not run (verdict {verdict}): it walks the engine's way"); }
        return false;
    }
}
#endif
