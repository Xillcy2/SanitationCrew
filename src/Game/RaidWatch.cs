using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>
/// Every hostile campaign with its town (spec §5.7, research 05 Q3): the views the raid block reads, and the after-raid notice for a raid on the
/// player's base, fired once per instance when it no longer blocks (Phase 2, no loaded raider within 300 m, and the RaidCommander hour past).
/// Polled every 30 ticks from the Director's SlowWorld.
/// </summary>
sealed class RaidWatch
{
    /// <summary>Radius used for an NPC town (TownSite has none): the player town default (BuildingRegistry.cs:131).</summary>
    const float SiteRadius = 2500;
    readonly Dictionary<RaidKey, double> phaseTwoSince = [];
    readonly HashSet<RaidKey> noticed = [];
    internal List<RaidView> Views { get; } = [];

    internal void Update(World world, PopulationSystem pop, PopulationData data, Options o, bool raidCommander, Func<Vector2, float, int>? countBodies)
    {
        Views.Clear();
        var seen = new HashSet<RaidKey>();
        int player = world.Player.Faction;
        foreach (var m in pop.Wars)
            foreach (var inst in m.Actives)
            {
                if (pop.CampaignOf(inst.CampaignId) is not { IsHostile: true } campaign) continue;
                if (TownOf(world, data, inst.Target) is not { } where || where.Item2 <= 0) continue;
                var (town, radius) = where;
                var key = new RaidKey(inst.Faction, inst.Id);
                seen.Add(key);
                double since = -1;
                if (inst.Phase == 2 && !phaseTwoSince.TryGetValue(key, out since)) phaseTwoSince[key] = since = world.GameHours;
                var view = new RaidView(town, radius, inst.Phase, RaiderNear(world, inst, town, radius), since);
                Views.Add(view);
                if (countBodies is not null && o.AfterRaidNotice && inst.Phase == 2 && inst.Target.PlayerTown > 0 && inst.Enemy == player
                    && campaign.Key == CampaignKey.AssaultTown && !noticed.Contains(key) && !Rules.RaidBlocks(town, [view], world.GameHours, raidCommander))
                {
                    noticed.Add(key);
                    int n = countBodies(town, radius + Rules.RaidMargin);
                    if (n >= 1) world.Post(Words.RaidOver(n));
                }
            }
        foreach (var k in phaseTwoSince.Keys.Where(k => !seen.Contains(k)).ToList()) phaseTwoSince.Remove(k);
        noticed.RemoveWhere(k => !seen.Contains(k));
    }

    /// <summary>For the save (spec §5.8): the raids already noticed and the hour each was first seen in Phase 2.</summary>
    internal (List<RaidKey> Noticed, List<RaidSince> PhaseTwo) Export() =>
        ([.. noticed.OrderBy(k => k.Faction).ThenBy(k => k.Id)], [.. phaseTwoSince.OrderBy(kv => kv.Key.Faction).ThenBy(kv => kv.Key.Id).Select(kv => new RaidSince(kv.Key, kv.Value))]);

    /// <summary>After a load: raid ids are the game's own (saved), so a finished raid stays noticed.</summary>
    internal void Import(IEnumerable<RaidKey> noticedRaids, IEnumerable<RaidSince> phaseTwo)
    {
        noticed.Clear(); phaseTwoSince.Clear();
        foreach (var k in noticedRaids) noticed.Add(k);
        foreach (var p in phaseTwo) phaseTwoSince[p.Raid] = p.Hour;
    }

    static (Vector2, float)? TownOf(World world, PopulationData data, CampaignTown target)
    {
        if (target.PlayerTown > 0 && world.Buildings.FindTown(target.PlayerTown) is { } pt) return (new Vector2(pt.Position.X, pt.Position.Z), pt.Radius);
        if (target.Site >= 0 && target.Site < data.Sites.Count) { var p = data.Sites[target.Site].Position; return (new Vector2(p.X, p.Z), SiteRadius); }
        return null;
    }

    static bool RaiderNear(World world, CampaignInstance inst, Vector2 town, float radius)
    {
        var t = world.Characters;
        float reach = radius + Rules.RaidMargin;
        foreach (int pid in inst.Platoons)
        {
            if (world.Platoons.Find(pid) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } squad) continue;
            foreach (var member in squad.Members)
                if (t.TryResolveNext(member, out int s) && t.Cold(s) is { Medical.Dead: false }
                    && Vector2.Distance(new Vector2(t.Next[s].Position.X, t.Next[s].Position.Z), town) <= reach) return true;
        }
        return false;
    }
}
