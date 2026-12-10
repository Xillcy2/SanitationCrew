using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using SanitationCrew.Core;
using SanitationCrew.Game;
using SanitationCrew.Patches;

namespace SanitationCrew;

/// <summary>Sanitation Crew: a bought item calls an untouchable crew that carries the dead off (sanitation-crew-design.md in the notes).</summary>
public sealed class SanitationCrewMod : IMod
{
    internal static ModContext? Context;

    public void Initialize(ModContext c)
    {
        Context = c;
        Options.Current = SettingsPage.Register(c) ?? new Options();
        if (!Parts.InstallAll(c.Harmony, c.LogError))
        {
            c.LogError("a guard member is missing: Sanitation Crew is off (it never spawns a crew that can be hurt)");
            throw new InvalidOperationException("Sanitation Crew: guard patches unavailable");   // a throwing Initialize drops the registrations and removes the patches (IMod.cs)
        }
#if MEITOU_CURRENT
        EngineHooks.Register(c);   // item use and the corpse row through the engine's mod hooks (0.21.0 on)
#endif
        bool HasBody(Crew crew) => File.Exists(Path.Combine(c.Folder, "bodies", Ids.BodyFiles[(int)crew]));
        c.AddSystem("director", build =>
        {
            if (build.Find<PopulationSystem>() is not { } pop) { Director.Current = null; CrewSet.Clear(); ClockHold.Reserved.Clear(); c.LogError("no population system in this world: off for it"); return null!; }
            // Raid Commander ships an entry RaidCommander.dll and one build per game layout (RaidCommander.Classic/.Modern, MeitouMods/_dual); older
            // packages were the one RaidCommander.dll. Any of them loaded means it runs.
            bool rc = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "RaidCommander" or "RaidCommander.Classic" or "RaidCommander.Modern");
            return Director.Current = new Director(pop, build.Find<CarrySystem>(), build.Find<BodySystem>(), build.Find<AnimationSystem>(), c.Population, rc, HasBody);
        }, SystemAnchor.AfterPart(StandardParts.Body));
        c.AddSystem("clock hold", _ => new ClockHold(), SystemAnchor.Before(StandardParts.Body));

        c.AddDebugCommand("Sanitation Crew: status", _ => Director.Current?.Status ?? "Sanitation Crew: no world");
        c.AddDebugCommand("Sanitation Crew: spawn N test corpses at the camera target", ctx =>
        {
            int n = int.TryParse(ctx.Field, out int v) ? v : 10;
            ctx.Enqueue(new TestCorpsesCommand(ctx.Target, n) { Tick = ctx.Tick + 1 });
            return $"asked for {n} test corpses";
        }, hasField: true);

        var noBody = Enum.GetValues<Crew>().Where(x => !HasBody(x)).Select(x => Ids.BodyFiles[(int)x]).ToList();
        if (noBody.Count > 0) c.Log($"no body file for [{string.Join(", ", noBody)}]: those crews copy the first unit's look at spawn");
#if MEITOU_MODERN
        c.Log($"ready: {Options.Current.Describe()}; parts {Parts.Summary}{(AiHold.Orders ? "; the crew walk by move orders (no Engaged on this game)" : "")}");
#else
        c.Log($"ready: {Options.Current.Describe()}; parts {Parts.Summary}");
#endif
    }

    internal static void Log(string line) => Context?.Log(line);
    internal static void LogError(string line) => Context?.LogError(line);
}
