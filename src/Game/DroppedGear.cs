using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>
/// The mod's own record of when a ground item was dropped and by whom (plan §1.7: the engine keeps none, GroundItems.cs:62-67). Written by the
/// GroundItems.Drop postfix (serial phases, the same thread as the sim), read when a unit starts a lift or a kneel, saved via the Director.
/// </summary>
static class DroppedGear
{
    internal static readonly Dictionary<int, GearRecord> ById = [];
    /// <summary>The world whose GroundItems we record (set by the Director every tick; null before the first tick).</summary>
    internal static World? World;
    /// <summary>True while this mod drops a body's inventory (DropWhereTheyLay): those items are never taken.</summary>
    [ThreadStatic] internal static bool OwnDrop;

    const float PlayerDropRadius2 = 20 * 20;

    internal static void Reset(World? world) { ById.Clear(); World = world; }

    /// <summary>Postfix body of GroundItems.Drop: the item just added is the last in the list (the cap removes from the front).</summary>
    internal static void Recorded(GroundItems items, ItemInstance item, Vector3 position)
    {
        if (World is not { } w || !ReferenceEquals(w.GroundItems, items) || items.Count == 0) return;
        var g = items.All[^1];
        if (!ReferenceEquals(g.Item, item)) return;
        ById[g.Id] = new GearRecord(item.Record, position, w.GameHours, PlayerNear(w, position), OwnDrop);
        if (ById.Count > 2 * GroundItems.MaxLimit) Prune(items);
    }

    static bool PlayerNear(World w, Vector3 p)
    {
        var t = w.Characters;
        for (int i = 0; i < t.HighWater; i++)
        {
            if (!t.Next[i].Alive || t.Cold(i) is not { IsPlayer: true }) continue;
            float dx = t.Next[i].Position.X - p.X, dz = t.Next[i].Position.Z - p.Z;
            if (dx * dx + dz * dz <= PlayerDropRadius2) return true;
        }
        return false;
    }

    internal static void Prune(GroundItems items)
    {
        foreach (int id in ById.Keys.Where(id => items.Find(id) is null).ToList()) ById.Remove(id);
    }

    /// <summary>Takes the loose items round a body that its fight dropped (spec §3 "Dropped gear"); how many went.</summary>
    internal static int Sweep(World world, Vector3 body, double diedHour)
    {
        int taken = 0;
        foreach (var g in world.GroundItems.All.ToList())
        {
            if (g.Slot is not null || g.Camp is not null || g.Fall is not null || g.OwnedBy >= 0) continue;   // slots, camps, limbs (own sweep), owned
            float d = Vector2.Distance(new Vector2(g.Position.X, g.Position.Z), new Vector2(body.X, body.Z));
            if (!Rules.TakesGear(ById.TryGetValue(g.Id, out var r) ? r : null, diedHour, d)) continue;
            world.GroundItems.Take(g.Id);
            ById.Remove(g.Id);
            taken++;
        }
        return taken;
    }

    /// <summary>The records of items still on the ground, at their current place (for the save).</summary>
    internal static List<GearRecord> ForSave(World world) =>
        [.. ById.Where(kv => world.GroundItems.Find(kv.Key) is not null).OrderBy(kv => kv.Key).Select(kv => kv.Value with { At = world.GroundItems.Find(kv.Key)!.Position })];

    /// <summary>After a load (ground item ids are new): bind each saved record to the item with that record id within 1 unit.</summary>
    internal static int Rebind(World world, IEnumerable<GearRecord> saved)
    {
        int bound = 0;
        foreach (var rec in saved)
            foreach (var g in world.GroundItems.All)
                if (!ById.ContainsKey(g.Id) && g.Item.Record == rec.Record && Vector3.DistanceSquared(g.Position, rec.At) <= 1) { ById[g.Id] = rec; bound++; break; }
        return bound;
    }
}
