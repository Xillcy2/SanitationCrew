using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>One scan of the character table (research 01 §8.4): the eligible corpses within range of a point, the severed limbs there, and their item count.</summary>
static class Survey
{
    internal sealed record Result(List<CharacterId> Bodies, List<int> Limbs, int Items, Dictionary<Skip, int> Skipped);

    internal static Result Run(World world, PopulationData data, Vector2 at, float range, Options o, IReadOnlyList<RaidView> raids, bool raidCommander)
    {
        var t = world.Characters;
        float r2 = range * range;
        long minAge = Rules.MinAgeTicks(world.TickSeconds);
        int player = world.Player.Faction;
        var crew = CrewSet.Current;
        var bodies = new List<CharacterId>(); var skipped = new Dictionary<Skip, int>(); int items = 0;
        for (int i = 0; i < t.HighWater; i++)
        {
            ref readonly var n = ref t.Next[i];
            if (!n.Alive || t.Cold(i) is not { } c) continue;
            var xz = new Vector2(n.Position.X, n.Position.Z);
            if (Vector2.DistanceSquared(xz, at) > r2 || c.Medical is not { Dead: true }) continue;   // the living are never listed
            var id = new CharacterId(i, n.Generation);
            var facts = new BodyFacts(
                Dead: true,
                AgeTicks: c.DiedTick >= 0 ? world.Tick - c.DiedTick : -1,
                Carried: !c.CarriedBy.IsNone,
                InSomething: c.InSomething != HeldState.None,
                UnclaimedBounty: c.Bounties?.Entries.Any(e => e.Amount > 0 && !e.Claimed) == true,
#if MEITOU_MODERN
                Unique: world.Uniques.RecordOf(id) is not null || Meitou.Simulation.Factions.UniqueCharacters.IsUnique(data.Db.Find(c.RecordId)),
#else
                Unique: world.Uniques.RecordOf(id) is not null || Meitou.Simulation.UniqueCharacters.IsUnique(data.Db.Find(c.RecordId)),
#endif
                Kind: KindOf(c, player, data),
                RaidBlocks: Rules.RaidBlocks(xz, raids, world.GameHours, raidCommander),
                IsCrew: crew.HasId(id));
            var skip = Rules.Eligible(facts, o, minAge);
            if (skip != Skip.None) { skipped[skip] = skipped.GetValueOrDefault(skip) + 1; continue; }
            bodies.Add(id);
            items += c.Inventory?.Items.Count ?? 0;
        }
        var limbs = new List<int>();
        foreach (var g in world.GroundItems.All)
            if (g.Fall is not null && Vector2.DistanceSquared(new Vector2(g.Position.X, g.Position.Z), at) <= r2) limbs.Add(g.Id);
        return new Result(bodies, limbs, items, skipped);
    }

    static BodyKind KindOf(CharacterCold c, int player, PopulationData data)
    {
        if (c.IsPlayer) return BodyKind.Own;
        if (c.Animal is not null || SquadRegistry.IsAnimal(c)) return BodyKind.Animal;
        if (player >= 0 && c.Faction >= 0 && c.Faction < data.Relations.Count && data.Relations.Get(c.Faction, player) >= FactionRelations.AllyThreshold) return BodyKind.Ally;
        return BodyKind.Stranger;
    }
}
