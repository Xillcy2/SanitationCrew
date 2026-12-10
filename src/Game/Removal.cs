using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Items;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>
/// Removing a body, SlowWorld only (CharacterTable.cs:726-737), in the spec §5.4 order: TryResolveNext (never IsAlive) → LetGo if our unit carries it →
/// DropWhereTheyLay drop (if set) → Uniques.Left → Characters.Remove. The engine's own incinerator/Burst order (BodySystem.cs:523-547,
/// ProductionSystem.Errands.cs:241-249).
/// </summary>
static class Removal
{
    internal enum Outcome { Removed, Gone, Held }

    /// <summary>
    /// Removes <paramref name="body"/>: <see cref="Outcome.Gone"/> when it no longer exists, <see cref="Outcome.Held"/> (nothing done) when it lies
    /// in a bed or a cage or someone other than <paramref name="ourCarrier"/> carries it (spec §3: never collected; we never make another
    /// carrier let go). DropWhereTheyLay drops its gear at <paramref name="dropAt"/> (where it lay), else where it is now.
    /// </summary>
    internal static Outcome Remove(World world, CarrySystem? carry, CharacterId body, bool dropGear, Vector3? dropAt = null, CharacterId? ourCarrier = null)
    {
        var t = world.Characters;
        if (!t.TryResolveNext(body, out int s) || t.Cold(s) is not { } c) return Outcome.Gone;
        if (c.InSomething != Meitou.Simulation.Locks.HeldState.None) return Outcome.Held;
        if (!c.CarriedBy.IsNone && t.TryResolveNext(c.CarriedBy, out int carrier))
        {
            if (ourCarrier is not { } ours || c.CarriedBy != ours) return Outcome.Held;
            carry?.LetGo(world, carrier);
        }
        var live = new CharacterId(s, t.Next[s].Generation);
        if (dropGear && c.Inventory is { } inv) DropAll(world, dropAt ?? t.Next[s].Position, inv);
        world.Uniques.Left(live);
        t.Remove(live);
        return Outcome.Removed;
    }

    /// <summary>The Burst drop (BodySystem.cs:530-541) with a fixed spiral instead of the luckyren roll, marked as ours.</summary>
    static void DropAll(World world, Vector3 at, Inventory inv)
    {
        DroppedGear.OwnDrop = true;
        try
        {
            int n = 0;
            foreach (var item in inv.Items)
            {
                float angle = n * 2.39996f, far = 4 + 2 * (n % 6), yaw = angle * 1.7f;
                item.Section = "main";
                var spot = at + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * far;
                spot.Y = world.Walkability.GroundHeight(spot.X, spot.Z, at.Y);
                world.GroundItems.Drop(item, spot, yaw);
                n++;
            }
            inv.Items.Clear();
        }
        finally { DroppedGear.OwnDrop = false; }
    }

    /// <summary>The given severed limbs (ground item ids) that are still on the ground as limbs (spec §3: those nearest this body).</summary>
    internal static int TakeLimbs(World world, IEnumerable<int> ids)
    {
        int n = 0;
        foreach (int id in ids)
            if (world.GroundItems.Find(id) is { Fall: not null }) { world.GroundItems.Take(id); n++; }
        return n;
    }

    /// <summary>Severed limbs (ground items with a FallSource) within 3 m of a body (spec §5.3): also those that fell after the call.</summary>
    internal static int SweepLimbs(World world, Vector3 at)
    {
        int n = 0;
        foreach (var g in world.GroundItems.All.Where(g => g.Fall is not null).ToList())
            if (Vector2.Distance(new Vector2(g.Position.X, g.Position.Z), new Vector2(at.X, at.Z)) <= Rules.SweepRadius) { world.GroundItems.Take(g.Id); n++; }
        return n;
    }

    /// <summary>The number of loose items the ground cap counts (GroundItems.Capped).</summary>
    internal static int Capped(World world) => world.GroundItems.All.Count(g => g.Item.Saved is null && g.Slot is null && g.Camp is null);
}
