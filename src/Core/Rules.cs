using System.Numerics;

namespace SanitationCrew.Core;

/// <summary>The mod's decisions as pure functions (no world): unit-tested in SanitationCrew.Tests.</summary>
public static class Rules
{
    /// <summary>= <c>World.SecondsPerGameHour</c> (Meitou.Simulation/World.cs:226); a test pins the two together.</summary>
    public const double SecondsPerGameHour = 1200.0 / 11;

    /// <summary>Two game minutes in ticks (spec §3 "bodies dead &lt; 2 game minutes" are never collected).</summary>
    public static long MinAgeTicks(double tickSeconds) => (long)Math.Ceiling(2.0 / 60 * SecondsPerGameHour / tickSeconds);

    /// <summary>Whether one corpse is collected, and why not. Order: identity first, then holds, then the player's choices.</summary>
    public static Skip Eligible(in BodyFacts b, Options o, long minAgeTicks)
    {
        if (b.IsCrew) return Skip.Crew;
        if (!b.Dead) return Skip.Alive;
        if (b.AgeTicks < 0 || b.AgeTicks < minAgeTicks) return Skip.TooFresh;
        if (b.Carried || b.InSomething) return Skip.Held;
        if (b.Unique) return Skip.Unique;
        if (b.UnclaimedBounty) return Skip.Bounty;
        if (b.RaidBlocks) return Skip.RaidOn;
        bool on = b.Kind switch
        {
            BodyKind.Own => o.CollectOwn,
            BodyKind.Ally => o.CollectAllies,
            BodyKind.Animal => o.CollectAnimals,
            _ => o.CollectEnemies,
        };
        return on ? Skip.None : Skip.KindOff;
    }

    /// <summary>Carry and walk speed of a unit, world units per sim second (5.5 m/s; units get SpeedOverride = this, plan §1.6).</summary>
    public const float Speed = 55;
    public const double LiftSeconds = 1.5, KneelSeconds = 4;

    /// <summary>Spec §3: clamp(ceil(bodies / perUnit), 2, max).</summary>
    public static int Units(int bodies, int perUnit, int max) => Math.Clamp((bodies + perUnit - 1) / Math.Max(1, perUnit), 2, Math.Max(2, max));

    /// <summary>
    /// Carry or bag one body (spec §5.3) and what it costs in sim seconds. <paramref name="finish"/> is the unit's projected finish time so far.
    /// </summary>
    public static (Work Work, double Cost) Decide(double finish, float toBody, float bodyToExit, bool onScreen, bool carriable, double budget)
    {
        double walk = toBody / Speed;
        double carry = walk + LiftSeconds + 2 * bodyToExit / Speed;
        if (onScreen && carriable && finish + carry <= budget + 1e-9) return (Work.Carry, carry);
        return (Work.Bag, walk + KneelSeconds);
    }

    /// <summary>The index of the nearest point not in <paramref name="taken"/> (-1: none); ties go to the lower index.</summary>
    public static int Nearest(Vector2 from, IReadOnlyList<Vector2> points, IReadOnlySet<int> taken)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            if (taken.Contains(i)) continue;
            float d = Vector2.DistanceSquared(from, points[i]);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>The per-body price of a call.</summary>
    public static long Cost(int bodies, int catsPerBody) => (long)bodies * catsPerBody;

    /// <summary>Why a call is refused by its cost mode ("cooldown", "money") or null.</summary>
    public static string? CostRefusal(CostMode mode, double nowHours, double cooldownEndHours, long money, long cost) => mode switch
    {
        CostMode.ReusableCooldown when nowHours < cooldownEndHours => "cooldown",
        CostMode.ReusablePerBody when money < cost => "money",
        _ => null,
    };

    /// <summary>
    /// Lift, bag, probe, pass or skip (spec §3 "Never collected", §5.3, plan §1.2). A body that cannot be lifted (race, held) is bagged. A liftable
    /// body is never bagged without asking the lift first (bagging would bypass another mod's veto): the split's carry is a lift, its bag a
    /// <see cref="LiftChoice.Probe"/>. A unit that cannot carry leaves it to <paramref name="otherCanCarry"/> (another unit, not the one already
    /// refused, that can); with none, an unasked body is bagged (nobody can ask) and a refused one skipped (it would wait forever). A body refused
    /// once must be lifted by the next able unit.
    /// </summary>
    public static LiftChoice Choose(Work work, bool unitCanCarry, bool otherCanCarry, bool bodyLiftable, bool refusedBefore)
    {
        if (!bodyLiftable) return LiftChoice.Bag;
        if (!unitCanCarry) return otherCanCarry ? LiftChoice.Pass : refusedBefore ? LiftChoice.Skip : LiftChoice.Bag;
        if (refusedBefore) return LiftChoice.Lift;
        return work == Work.Carry ? LiftChoice.Lift : LiftChoice.Probe;
    }

    /// <summary>Whether a unit may still collect its body (spec §3): not carried by anyone but this unit, not in a bed or a cage.</summary>
    public static bool StillOurs(bool carried, bool carriedByUnit, bool inSomething) => !inSomething && (!carried || carriedByUnit);

    /// <summary>Spec §3: each severed limb goes with the nearest body (the index into <paramref name="bodies"/>, ties to the lower; -1: no bodies).</summary>
    public static int[] LimbOwners(IReadOnlyList<Vector2> limbs, IReadOnlyList<Vector2> bodies)
    {
        var none = new HashSet<int>();
        return [.. limbs.Select(l => Nearest(l, bodies, none))];
    }

    /// <summary>300 m in world units: the raid margin round a town and "a raider near".</summary>
    public const float RaidMargin = 3000;
    /// <summary>3 m: severed limbs and dropped gear are swept within this of a body.</summary>
    public const float SweepRadius = 30;

    /// <summary>Spec §3 <c>Rules.RaidBlocks</c> (plan §1.8 for the RaidCommander hour).</summary>
    public static bool RaidBlocks(Vector2 body, IEnumerable<RaidView> raids, double nowHours, bool raidCommander)
    {
        foreach (var r in raids)
        {
            if (Vector2.Distance(body, r.Town) > r.Radius + RaidMargin) continue;
            if (r.Phase is 0 or 1) return true;
            if (r.Phase != 2) continue;
            if (r.RaiderNear) return true;
            if (raidCommander && (r.PhaseTwoSince < 0 || nowHours - r.PhaseTwoSince < 1)) return true;
        }
        return false;
    }

    /// <summary>A refused lift: retry with another unit; a second refusal by a different unit skips the body for good.</summary>
    public static VetoStep OnRefused(int previousRefuser, int unit) => previousRefuser >= 0 && previousRefuser != unit ? VetoStep.Skip : VetoStep.Retry;

    /// <summary>Whether a ground item vanishes with the body (spec §3 "Dropped gear").</summary>
    public static bool TakesGear(GearRecord? record, double bodyDiedHour, float distance) =>
        record is { Player: false, Mod: false } r && distance <= SweepRadius && r.Hour >= bodyDiedHour - 10.0 / 60 - 1e-9;

    /// <summary>The game hour a corpse died, from its DiedTick (unknown, -1: now).</summary>
    public static double DiedHour(double nowHours, long tick, long diedTick, double tickSeconds) =>
        diedTick < 0 ? nowHours : nowHours - (tick - diedTick) * tickSeconds / SecondsPerGameHour;

    /// <summary>The engine's held-corpse age cap, 6 game hours, in ticks.</summary>
    public static long HoldTicks(double tickSeconds) => (long)(6 * SecondsPerGameHour / tickSeconds);
}
