using System.Numerics;
using Meitou.Simulation;

namespace SanitationCrew.Game;

/// <summary>F10 debug row 2 / the test helper: N plain townsmen spawned in a grid at a point and killed the next tick (DebugDamage, DebugCommands.cs:112-125; no debug gate, PlayerState.cs:325-326).</summary>
static class TestCorpses
{
    /// <summary>Barman (base game): a plain townsman with a little gear.</summary>
    internal const string Record = "1187-gamedata.base";

    internal static IReadOnlyList<CharacterId> Spawn(World world, PopulationSystem pop, Vector3 at, int count)
    {
        count = Math.Clamp(count, 1, 60);
        var offsets = Enumerable.Range(0, count).Select(i => new Vector2(i % 8 * 20f, i / 8 * 20f)).ToList();
        var ids = pop.SpawnSandboxSquad(world, Record, new Vector2(at.X, at.Z), offsets, 0, 0, null);
        // DebugDamage names a part by its BODY_PART template string id, not its name (DebugCommands.cs:196-201: a name such as "Chest" matches
        // nothing and the blow is skipped). Each corpse gets one blow on its own vital torso part (the Barman: Stomach 100-gamedata.quack, sim check),
        // read from its body as spawned, so a race with other part ids dies too and no head or limb is cut off.
        foreach (var id in ids)
            if (world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s)?.Medical is { } m && VitalPart(m) is { } part)
                world.Defer(new DebugDamage([id], 10000, part) { Tick = world.Tick + 1 });
        SanitationCrewMod.Log($"test corpses: {ids.Count} spawned at ({at.X:0},{at.Z:0}), killed next tick");
        return ids;
    }

    /// <summary>The template id of the body's first vital torso part, else its first vital part (null: none).</summary>
    internal static string? VitalPart(Meitou.Simulation.Bodies.MedicalState m) =>
        (m.Parts.FirstOrDefault(p => p.Template.Vital && p.Template.Type == Meitou.Data.Gameplay.Bodies.BodyPartType.Torso) ?? m.Parts.FirstOrDefault(p => p.Template.Vital))?.Template.StringId;
}
