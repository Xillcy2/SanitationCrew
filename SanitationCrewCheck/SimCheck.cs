using System.Numerics;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using SanitationCrew.Core;
using SanitationCrew.Game;
using SanitationCrew.Patches;
using SanitationCrew;

static class SimCheck
{
    sealed class Probe : ITickSystem
    {
        public readonly Queue<Action<World>> Slow = new();
        public void SlowWorld(World world) { while (Slow.Count > 0) Slow.Dequeue()(world); }
    }

    // A minimal human (copy of MiningLimitsCheck's): enough for MedicalState.Create and the body tick.
    static readonly BodyPartTemplate Head = new() { StringId = "32-t", Name = "Head", Type = BodyPartType.Head, Collapses = true, Vital = true, Severance = true, CollapsePart = 1, AffectsSkills = 0.6f, KoMult = 2 };
    static readonly BodyPartTemplate Chest = new() { StringId = "101-t", Name = "Chest", Type = BodyPartType.Torso, Collapses = true, Vital = true, CollapsePart = 1, KoMult = 1 };
    static readonly BodyPartTemplate LeftArm = new() { StringId = "28-t", Name = "Left Arm", Type = BodyPartType.Arm, Collapses = true, Severance = true, CollapsePart = 4, AffectsSkills = 0.25f, KoMult = 0.5f };
    static readonly BodyPartTemplate RightLeg = new() { StringId = "31-t", Name = "Right Leg", Type = BodyPartType.Leg, Collapses = true, Severance = true, CollapsePart = 16, KoMult = 0.5f };
    static readonly RaceData Human = new()
    {
        StringId = "17-t", Name = "Greenlander", StatMultipliers = RaceData.BuildStatMap([4, 12, 13], [0]),
        Anatomy = [new AnatomyEntry(Head, 80, 100), new AnatomyEntry(Chest, 140, 100), new AnatomyEntry(LeftArm, 80, 100), new AnatomyEntry(RightLeg, 80, 100)],
    };

    static GameDatabase Database()
    {
#if MEITOU_MODERN
        var item = new FcsRecord { StringId = "junk-t", Flags = 0x10, Name = "Junk", RecordType = FcsRecordType.Item };   // the naming pass: ITEM became Item
#else
        var item = new FcsRecord { StringId = "junk-t", Flags = 0x10, Name = "Junk", RecordType = FcsRecordType.ITEM };
#endif
        item.Floats["weight kg"] = 1;
        item.Ints["stackable"] = 1;
        var file = new FcsFile();
        file.Records.Add(item);
        var db = new GameDatabase();
        db.Apply(file, "check.mod");
        return db;
    }

    /// <summary>Outside a tick the table's Next is the buffer of two ticks ago (CharacterTable.EndTick swaps them): read Previous through IsAlive.</summary>
    static bool Alive(World world, CharacterId id) => world.Characters.IsAlive(id);

    internal static void Run(Action<bool, string> check)
    {
        Console.WriteLine("sim");
        var harmony = new Harmony("sanitationcrew.check.sim");
        GearPatch.Install(harmony);
        var db = Database();
        var items = new ItemFactory(db, GameConstants.Default);
        var walk = new OpenGroundWalkability((_, _) => 300);
        var probe = new Probe();
        using var world = new World(new WorldSettings { Seed = 5, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
            [new PlayerSystem(), new MovementSystem(new PathService(walk, true)), new ClockHold(), new BodySystem(GameConstants.Default), probe]);
        world.Player.Faction = 2;
        DroppedGear.Reset(world);
        ClockHold.Reserved.Clear();
        CharacterId Add(Vector3 at, bool player) => world.Characters.Spawn(
            new CharacterHot { Position = at, MaxSpeed = 40, WalkSpeed = 15, Task = (byte)CharacterTask.Idle },
            new CharacterCold { Name = "c", Race = Human, Stats = new CharacterStats(), Medical = MedicalState.Create(Human, 50), Inventory = new Inventory(), IsPlayer = player, Faction = player ? 2 : 3 }, 0);
        try
        {
            // 1. Clock hold: two "corpses" 2 s from decay; only the reserved one survives 4 s more.
            var held = Add(new Vector3(1000, 300, 1000), false);
            var free = Add(new Vector3(1200, 300, 1000), false);
            // The world clock must pass 12 h first: a DiedTick below 0 means "alive" (CharacterTable.cs:212), so a corpse of tick 1 cannot be 12 h old.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (world.Tick <= BodySystem.CorpseTicksOf(world) + 120) Compat.Tick(world);
            Console.WriteLine($"     (ran {world.Tick} ticks to pass 12 h in {clock.Elapsed.TotalSeconds:0.0} s)");
            long old = world.Tick - BodySystem.CorpseTicksOf(world) + 60;
            world.Characters.Cold(held.Slot)!.DiedTick = old;
            world.Characters.Cold(free.Slot)!.DiedTick = old;
            ClockHold.Reserved.Add(held);
            for (int i = 0; i < 120; i++) Compat.Tick(world);
            check(Alive(world, held) && !Alive(world, free), "clock hold: the reserved corpse outlives the 12 h decay, the other goes");
            check(world.Characters.Cold(held.Slot)!.DiedTick >= 0, "clock hold never writes DiedTick < 0");
            ClockHold.Reserved.Clear();

            // 2. Removal with DropWhereTheyLay: body gone, its 3 items on the ground, recorded as the mod's own.
            var body = Add(new Vector3(2000, 300, 2000), false);
            for (int i = 0; i < 3; i++) SanitationCrew.Game.InventoryAdd.Add(world.Characters.Cold(body.Slot)!.Inventory!, items.Create("junk-t")!);
            bool removed = false;
            probe.Slow.Enqueue(w => removed = Removal.Remove(w, null, body, dropGear: true) == Removal.Outcome.Removed);
            Compat.Tick(world);
            check(removed && !Alive(world, body), "removal: the body is gone (SlowWorld)");
            check(world.GroundItems.Count == 3 && world.GroundItems.All.All(g => DroppedGear.ById.TryGetValue(g.Id, out var r) && r.Mod),
                $"removal: 3 items dropped where it lay, recorded as ours ({world.GroundItems.Count} on the ground)");

            // 3. Drop record and the gear sweep: a drop by a player's feet is the player's; a drop in a fight near a body is taken; ours stay.
            var me = Add(new Vector3(3000, 300, 3000), true);
            Compat.Tick(world);
            world.GroundItems.Drop(items.Create("junk-t")!, new Vector3(3005, 300, 3000), 0);   // 0.5 m from a player character
            world.GroundItems.Drop(items.Create("junk-t")!, new Vector3(3500, 300, 3000), 0);   // 50 m away: a fight drop
            var playerDrop = world.GroundItems.All[^2]; var fightDrop = world.GroundItems.All[^1];
            check(DroppedGear.ById[playerDrop.Id].Player && !DroppedGear.ById[fightDrop.Id].Player, "drop record: the player's drop is marked, the other not");
            int taken = 0;
            probe.Slow.Enqueue(w => taken = DroppedGear.Sweep(w, new Vector3(3510, 300, 3000), w.GameHours));
            probe.Slow.Enqueue(w => taken += DroppedGear.Sweep(w, new Vector3(3000, 300, 3000), w.GameHours));
            probe.Slow.Enqueue(w => taken += DroppedGear.Sweep(w, new Vector3(2000, 300, 2000), w.GameHours));
            Compat.Tick(world);
            check(taken == 1 && world.GroundItems.Find(fightDrop.Id) is null && world.GroundItems.Find(playerDrop.Id) is not null && world.GroundItems.Count == 4,
                $"gear sweep: only the fight drop went ({taken} taken)");

            // 4. Limbs: a ground item with a FallSource within 3 m goes with the body; one 10 m away stays.
            world.GroundItems.Drop(items.Create("junk-t")!, new Vector3(4000, 300, 4000), 0, new FallSource(me, "Bip01 L UpperArm", world.Tick));
            world.GroundItems.Drop(items.Create("junk-t")!, new Vector3(4100, 300, 4000), 0, new FallSource(me, "Bip01 L UpperArm", world.Tick));
            int limbs = 0;
            probe.Slow.Enqueue(w => limbs = Removal.SweepLimbs(w, new Vector3(4010, 300, 4000)));
            Compat.Tick(world);
            check(limbs == 1, $"limb sweep: one limb within 3 m taken ({limbs})");

            // 5. Save round-trip of the gear records re-binds by record and place.
            var saved = DroppedGear.ForSave(world);
            DroppedGear.ById.Clear();
            int bound = DroppedGear.Rebind(world, saved);
            check(bound == saved.Count && saved.Count == world.GroundItems.Count, $"gear records re-bound after a load: {bound} of {saved.Count} ({world.GroundItems.Count} on the ground)");
        }
        catch (Exception e) { check(false, $"sim threw {e.GetType().Name}: {e.Message}"); }
        finally { harmony.UnpatchAll("sanitationcrew.check.sim"); }
        try { SpawnMidGame(check); }
        catch (Exception e) { check(false, $"spawn check threw {e.GetType().Name}: {e.Message}"); }
    }

    static string KenshiFolder()
    {
        string launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "launcher.json");
        return System.Text.Json.JsonDocument.Parse(File.ReadAllText(launcher)).RootElement.GetProperty("KenshiPath").GetString()!;
    }

    /// <summary>
    /// 6. With the real base-game data plus our generated .mod: each crew's sandbox squad spawned mid-game (tick 30, from SlowWorld, as the
    /// Director does; the doc comment of SpawnSandboxSquad says "before the first tick", PopulationSystem.Sandbox.cs:68) appears in the world,
    /// and every unit can run the lift row and both of Walker's rows (TaskStart.Eligible, TaskStart.cs:156) and can carry (CarrySystem.CanCarry,
    /// CarrySystem.cs:76-77). A unit failing these would bag everything or never walk.
    /// 7. The F10 test corpses (TestCorpses.Spawn: DebugDamage through the real PlayerSystem) are dead a few ticks later.
    /// 8. With the guard patches on and the units in the CrewSet: a unit's own lift of a test corpse starts (BeginPickUp true) and ends with the
    /// body on its shoulder (the engine's PickUp act-out, CarrySystem.cs:330-341); a lift of a body that is in the CrewSet is refused.
    /// </summary>
    static void SpawnMidGame(Action<bool, string> check)
    {
        // SanitationCrewCheck/bin/<layout>/Release/net10.0 -> the mod folder (MeitouMods/_dual: one bin folder per game layout).
        string mod = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "out", SanitationCrew.Ids.File));
        if (!File.Exists(mod)) { check(false, $"spawn: {mod} missing (run SanitationCrewTools generate)"); return; }
        var install = Meitou.Content.GameInstall.Open(KenshiFolder());
        var order = LoadOrder.BaseGame(install);
        order.Entries.Add(new LoadOrderEntry(SanitationCrew.Ids.File, mod));
        var db = Compat.Load(order);
        // The game's appearance source (GameHost.cs:205): without it a record with no race list of its own (the test corpses' Barman) gets no race at all.
        var data = PopulationData.Create(db, [], new GeneratedAppearances(db, install.Root));
        var pop = new PopulationSystem(data);
        var walk = new OpenGroundWalkability((_, _) => 300);
        var probe = new Probe();
        var carry = new Meitou.Simulation.Carrying.CarrySystem(data.Bodies.Constants, data.BodyOptions);
        // The game's order (StandardSystems.cs:160-185): population, player (applies DebugDamage with the data), movement, body, carry.
        using var world = new World(new WorldSettings { Seed = 7, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
            [pop, new PlayerSystem(data), new MovementSystem(new PathService(walk, true)), new BodySystem(data.Bodies.Constants, data.BodyOptions, 1, db), carry, probe]);
        var harmony = new Harmony("sanitationcrew.check.spawn");
        Guard.Install(harmony);
        try { SpawnCrews(check, data, pop, carry, world, probe); }
        finally { harmony.UnpatchAll("sanitationcrew.check.spawn"); CrewSet.Set(world, []); }
        DirectorJob(check, data, db);
        ItemUse(check, data, db);
#if MEITOU_CURRENT
        GameSystems(check, data, db);
#endif
    }

#if MEITOU_CURRENT
    /// <summary>
    /// 11. A whole job in a world of the game's own systems (StandardSystems.Build: the AI, combat, aggro, flee, crime, trade... as the game runs
    /// them; the Director after the body system, the clock hold before it, as the mod adds them): the units walk to three bodies spread round the
    /// call, carry or bag them, and leave, with the AI's chooser running on them the whole time. Before 2026-11-23 nothing ran the crew with the AI
    /// on; on a game without CharacterCold.Engaged (0.22.2-nightly.20261123 on) the crew are held by their move orders instead (AiHold).
    /// </summary>
    static void GameSystems(Action<bool, string> check, PopulationData data, GameDatabase db)
    {
        var before = Options.Current;
        var beforeDirector = Director.Current;
        Options.Current = new Options { SpeechBubbles = false, BodiesPerUnit = 1, Cost = CostMode.OneUse };
        var harmony = new Harmony("sanitationcrew.check.game");
        try
        {
            Guard.Install(harmony);
            var walk = new OpenGroundWalkability((_, _) => 300);
            var set = StandardSystems.Build(data, walk);
            var pop = set.Population!;
            var bodies = set.Systems.OfType<BodySystem>().FirstOrDefault();
            var director = Director.Current = new Director(pop, set.Carry, bodies, null, data, false, _ => false);
            var probe = new Probe();
            var systems = set.Systems.ToList();
            int body = bodies is null ? systems.Count : systems.IndexOf(bodies);
            systems.Insert(body, new ClockHold());
            systems.Insert(body + 2 > systems.Count ? systems.Count : body + 2, director);
            systems.Add(probe);
            using var world = new World(new WorldSettings { Seed = 17, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk, systems);
            var t = world.Characters;
            var messages = new List<string>();
            void Run(int n) { for (int i = 0; i < n; i++) { Compat.Tick(world); messages.AddRange(world.TakeMessages()); } }
            world.Player.Faction = data.Relations.IndexOf(Meitou.Data.Gameplay.FactionData.PlayerId);
            Run(30);
            var call = new Vector3(5000, 300, 5000);
            CharacterId player = CharacterId.None;
            var targets = new List<CharacterId>();
            probe.Slow.Enqueue(w =>
            {
                player = pop.SpawnSandboxSquad(w, TestCorpses.Record, new Vector2(call.X, call.Z), [Vector2.Zero], 0, 0, w.Player.Faction)[0];
                var pc = w.Characters.Cold(player.Slot)!;
                pc.IsPlayer = true;
                SanitationCrew.Game.InventoryAdd.Add(pc.Inventory!, data.Items.Create(SanitationCrew.Ids.ItemBeacon)!);
                foreach (var at in new[] { new Vector3(80, 0, 0), new Vector3(-60, 0, 70), new Vector3(30, 0, -500) })
                    targets.Add(TestCorpses.Spawn(w, pop, call + at, 1)[0]);
                w.Defer(new CameraViewCommand(call + new Vector3(0, 400, 0), new Vector3(0, -1, 0), 1.2f, 1.5f, 600) { Tick = w.Tick + 1 });
            });
            Run(150);
            bool ready = targets.Count == 3 && targets.All(b => t.IsAlive(b) && t.Cold(b.Slot) is { Medical.Dead: true });
            int dead = targets.Count(b => t.IsAlive(b) && t.Cold(b.Slot) is { Medical.Dead: true });
            check(ready, $"game systems: a player character, three dead bodies and a camera ({dead} dead)");
            if (!ready) return;
            messages.Clear();
            probe.Slow.Enqueue(w =>
            {
                var pc = w.Characters.Cold(player.Slot)!;
                director.Call(w, player, pc.Inventory!.All().First(i => i.Record == SanitationCrew.Ids.ItemBeacon), pc.Inventory);
            });
            Run(12);
            var units = Enumerable.Range(0, t.HighWater).Where(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot).ToList();
            check(director.Working && units.Count == 3 && units.All(i => t.Cold(i)!.Ai is not null),
                $"game systems: the call spawned 3 units, each with an AI mind ({units.Count} units, minds {units.Count(i => t.Cold(i)!.Ai is not null)}) [{string.Join(" | ", messages)}]");
            int ticks = 0, wrong = 0;
            var seen = new HashSet<string>();
            while (director.Working && ticks++ < 9000)
            {
                Run(1);
                Trace(world, ticks);
                // A unit's task must be the Director's: its walks (an order's, or the engine walk it started), its lift, a kneel or standing idle.
                foreach (int i in units)
                    if (t.Previous[i].Alive && t.Cold(i) is { } c && c.Running is { } run && (CharacterTask)t.Previous[i].Task is not (CharacterTask.Idle or CharacterTask.GoTo or CharacterTask.PickUp))
                    {
                        wrong++;
                        seen.Add($"{(CharacterTask)t.Previous[i].Task} ({run.Source} {run.Row})");
                    }
            }
            var job = director.LastJob;
            check(!director.Working && targets.All(b => !t.IsAlive(b)),
                $"game systems: the job finished and all three bodies were collected ({ticks} ticks; carried {job.Carried}, bagged {job.Bagged}, vanished {job.Vanished}, skipped {job.Skipped})");
            check(wrong == 0, $"game systems: no unit was put on a task of its own AI during the job ({wrong} unit-ticks{(seen.Count > 0 ? ": " + string.Join(", ", seen) : "")})");
            bool noUnits = !Enumerable.Range(0, t.HighWater).Any(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot);
            check(noUnits && CrewSet.Current.Count == 0, "game systems: at the end no unit is left and the crew set is empty");
            Console.WriteLine($"     game systems: {AiHold.Mode}");
        }
        catch (Exception e) { check(false, $"game systems threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        finally { harmony.UnpatchAll("sanitationcrew.check.game"); Options.Current = before; Director.Current = beforeDirector; CrewSet.Clear(); ClockHold.Reserved.Clear(); }
    }
#endif

    /// <summary>
    /// 10. The player's right click, end to end through the real PlayerSystem: a QuickMoveItem on the beacon in a player character's own window goes
    /// PlayerSystem.Inputs -> the game's QuickMove (PlayerSystem's own up to 0.17.2, its QuickMoves part from 0.17.3) -> our prefix -> Director.Call:
    /// the crew comes and the one-use beacon is taken. Before 2026-11-11 nothing tested this path, and 0.17.3 had switched it off unseen.
    /// </summary>
    static void ItemUse(Action<bool, string> check, PopulationData data, GameDatabase db)
    {
        var before = Options.Current;
        var beforeDirector = Director.Current;
        Options.Current = new Options { SpeechBubbles = false, BodiesPerUnit = 1, Cost = CostMode.OneUse };
        var harmony = new Harmony("sanitationcrew.check.itemuse");
        try
        {
            check(Hooks.QuickMove is not null, $"item use: the game's QuickMove found ({Hooks.QuickMove?.DeclaringType?.Name}.{Hooks.QuickMove?.Name})");
            if (Hooks.QuickMove is null) return;
            Guard.Install(harmony);
#if MEITOU_CURRENT
            // The Current build (0.21.0 on) takes the click through the engine's item uses, as the game registers a mod's AddItemUse.
            var uses = new SimulationExtensions();
            foreach (string record in SanitationCrew.Ids.Items) uses.ItemUses[record] = SanitationCrew.Patches.EngineHooks.Use;
            var players = new PlayerSystem(data) { Extensions = uses };
#else
            PlayerSide.InstallItemUse(harmony);
            var players = new PlayerSystem(data);
#endif
            var pop = new PopulationSystem(data);
            var walk = new OpenGroundWalkability((_, _) => 300);
            var probe = new Probe();
            var carry = new Meitou.Simulation.Carrying.CarrySystem(data.Bodies.Constants, data.BodyOptions);
            var bodies = new BodySystem(data.Bodies.Constants, data.BodyOptions, 1, db);
            var director = Director.Current = new Director(pop, carry, bodies, null, data, false, _ => false);
            using var world = new World(new WorldSettings { Seed = 13, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
                [pop, players, new MovementSystem(new PathService(walk, true)), new ClockHold(), bodies, carry, director, probe]);
            var t = world.Characters;
            var messages = new List<string>();
            void Run(int n) { for (int i = 0; i < n; i++) { Compat.Tick(world); messages.AddRange(world.TakeMessages()); } }
            world.Player.Faction = data.Relations.IndexOf(Meitou.Data.Gameplay.FactionData.PlayerId);
            Run(30);
            var call = new Vector3(5000, 300, 5000);
            CharacterId player = CharacterId.None, body = CharacterId.None;
            probe.Slow.Enqueue(w =>
            {
                player = pop.SpawnSandboxSquad(w, TestCorpses.Record, new Vector2(call.X, call.Z), [Vector2.Zero], 0, 0, w.Player.Faction)[0];
                var pc = w.Characters.Cold(player.Slot)!;
                pc.IsPlayer = true;
                Compat.Engage(pc);
                SanitationCrew.Game.InventoryAdd.Add(pc.Inventory!, data.Items.Create(SanitationCrew.Ids.ItemBeacon)!);
                body = TestCorpses.Spawn(w, pop, call + new Vector3(50, 0, 0), 1)[0];
                w.Defer(new CameraViewCommand(call + new Vector3(0, 400, 0), new Vector3(0, -1, 0), 1.2f, 1.5f, 600) { Tick = w.Tick + 1 });
            });
            Run(150);   // dead, and older than 2 game minutes
            bool ready = t.IsAlive(body) && t.Cold(body.Slot) is { Medical.Dead: true }
                && t.Cold(player.Slot)?.Inventory?.All().Any(i => i.Record == SanitationCrew.Ids.ItemBeacon) == true;
            check(ready, "item use: a player character with a beacon and one dead body in place");
            if (!ready) return;
            messages.Clear();
            // The window's right click (InventoryWindows.cs: a token of the item as the window shows it, not into another character's window).
            probe.Slow.Enqueue(w =>
            {
                var all = w.Characters.Cold(player.Slot)!.Inventory!.All().ToList();
                int index = all.FindIndex(i => i.Record == SanitationCrew.Ids.ItemBeacon);
                var it = all[index];
                w.Defer(new QuickMoveItem(player, new InventoryItemToken(index, it.Record, it.Section, it.X, it.Y, it.Quantity, it.Quality), false, false)
                    { Tick = w.Tick + 1 });
            });
            Run(12);
            int units = Enumerable.Range(0, t.HighWater).Count(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot);
            bool taken = t.Cold(player.Slot)?.Inventory?.All().Any(i => i.Record == SanitationCrew.Ids.ItemBeacon) == false;
            check(director.Working && units > 0 && CrewSet.Current.Count == units && taken,
                $"item use: the right click called the crew ({units} units, working {director.Working}, beacon taken {taken}) [{string.Join(" | ", messages)}]");
            int ticks = 0;
            while (director.Working && ticks++ < 9000) { Run(1); Trace(world, ticks); }
            check(!director.Working && !t.IsAlive(body), $"item use: the job finished and the body was collected ({ticks} ticks)");
        }
        catch (Exception e) { check(false, $"item use threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        finally { harmony.UnpatchAll("sanitationcrew.check.itemuse"); Options.Current = before; Director.Current = beforeDirector; CrewSet.Clear(); ClockHold.Reserved.Clear(); }
    }

    /// <summary>SC_TRACE=1: every second of a job, each unit's task, position, carry and order queue (a diagnostic for comparing game versions).</summary>
    static void Trace(World world, int ticks)
    {
        if (Environment.GetEnvironmentVariable("SC_TRACE") != "1" || ticks % 30 != 0) return;
        var t = world.Characters;
        var parts = new List<string>();
        for (int i = 0; i < t.HighWater; i++)
            if (t.Previous[i].Alive && t.Cold(i) is { } c && SanitationCrew.Ids.Characters.Contains(c.RecordId))
            {
                var q = c.GetType().GetProperty("OrderQueue")?.GetValue(c) is System.Collections.IEnumerable oq ? oq.Cast<object>().Count().ToString() : "-";
                parts.Add($"{i}:{(CharacterTask)t.Previous[i].Task} ({t.Previous[i].Position.X:0},{t.Previous[i].Position.Z:0}) carry {!c.Carrying.IsNone} q {q} walk {c.WalkEnd}");
            }
        Console.WriteLine($"     t{ticks}: {string.Join(" | ", parts)}");
    }

    /// <summary>A body another mod refuses to lift (the Guild &amp; Quests trial stand-in, patched on BeginPickUp like GQ).</summary>
    static CharacterId vetoed = CharacterId.None;
    static bool VetoLift(CharacterId body, ref bool __result)
    {
        if (body != vetoed) return true;
        __result = false;
        return false;
    }

    /// <summary>
    /// 9. A whole job through the real Director (its SlowWorld in a real world): four bodies by the call, a camera so two are on screen (carried)
    /// and two off it (bagged after a lift probe). During the job the player lifts one (B): it must be left, and the player still carries it.
    /// One off screen (D) refuses every lift (another mod's veto): it must be skipped, never bagged. A unit removed from outside leaves the crew
    /// set. The carried body's gear (Drop where they lay) lies where it lay, not at the exit. At the end: no units, an empty crew set, no held
    /// clocks. Then a call whose bodies are gone before the crew comes gives the item back; a world change and a new Director clear the crew set.
    /// </summary>
    static void DirectorJob(Action<bool, string> check, PopulationData data, GameDatabase db)
    {
        var before = Options.Current;
        Options.Current = new Options { Gear = GearMode.DropWhereTheyLay, SpeechBubbles = false, BodiesPerUnit = 1, Cost = CostMode.OneUse };
        var harmony = new Harmony("sanitationcrew.check.director");
        Guard.Install(harmony);
        GearPatch.Install(harmony);
        harmony.Patch(Hooks.BeginPickUp, prefix: new HarmonyMethod(typeof(SimCheck), nameof(VetoLift)) { priority = Priority.First });
        try
        {
            var pop = new PopulationSystem(data);
            var walk = new OpenGroundWalkability((_, _) => 300);
            var probe = new Probe();
            var carry = new Meitou.Simulation.Carrying.CarrySystem(data.Bodies.Constants, data.BodyOptions);
            var bodies = new BodySystem(data.Bodies.Constants, data.BodyOptions, 1, db);
            var director = new Director(pop, carry, bodies, null, data, false, _ => false);
            using var world = new World(new WorldSettings { Seed = 11, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
                [pop, new PlayerSystem(data), new MovementSystem(new PathService(walk, true)), new ClockHold(), bodies, carry, director, probe]);
            DirectorRun(check, data, pop, carry, director, world, probe, walk, db);
        }
        catch (Exception e) { check(false, $"director job threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        finally { harmony.UnpatchAll("sanitationcrew.check.director"); Options.Current = before; vetoed = CharacterId.None; }
    }

    static void DirectorRun(Action<bool, string> check, PopulationData data, PopulationSystem pop, Meitou.Simulation.Carrying.CarrySystem carry, Director director,
        World world, Probe probe, OpenGroundWalkability walk, GameDatabase db)
    {
        var t = world.Characters;
        var messages = new List<string>();
        void Run(int n) { for (int i = 0; i < n; i++) { Compat.Tick(world); messages.AddRange(world.TakeMessages()); } }
        world.Player.Faction = data.Relations.IndexOf(Meitou.Data.Gameplay.FactionData.PlayerId);
        Run(30);
        var call = new Vector3(5000, 300, 5000);
        CharacterId player = CharacterId.None;
        CharacterId A = default, B = default, C = default, D = default;
        probe.Slow.Enqueue(w =>
        {
            player = pop.SpawnSandboxSquad(w, TestCorpses.Record, new Vector2(call.X, call.Z), [Vector2.Zero], 0, 0, w.Player.Faction)[0];
            var pc = w.Characters.Cold(player.Slot)!;
            pc.IsPlayer = true;
            Compat.Engage(pc);
            SanitationCrew.Game.InventoryAdd.Add(pc.Inventory!, data.Items.Create(SanitationCrew.Ids.ItemBeacon)!);
            A = TestCorpses.Spawn(w, pop, call + new Vector3(50, 0, 0), 1)[0];      // on screen: carried
            B = TestCorpses.Spawn(w, pop, call + new Vector3(0, 0, 50), 1)[0];      // on screen: the player lifts it
            C = TestCorpses.Spawn(w, pop, call + new Vector3(560, 0, 0), 1)[0];     // off screen: probed, then bagged
            D = TestCorpses.Spawn(w, pop, call + new Vector3(0, 0, -560), 1)[0];    // off screen: every lift refused
            SanitationCrew.Game.InventoryAdd.Add(w.Characters.Cold(A.Slot)!.Inventory!, data.Items.Create(SanitationCrew.Ids.ItemBell)!);
            // Looking straight down from 40 m with a 60 m view range: the bodies 5 m away are on screen, those 56 m away and the 60 m spawn ring are not.
            w.Defer(new CameraViewCommand(call + new Vector3(0, 400, 0), new Vector3(0, -1, 0), 1.2f, 1.5f, 600) { Tick = w.Tick + 1 });
        });
        Run(150);   // dead, and older than 2 game minutes
        vetoed = D;
        var lay = new Dictionary<CharacterId, Vector3>();
        foreach (var x in new[] { A, B, C, D }) if (t.IsAlive(x)) lay[x] = t.Previous[x.Slot].Position;
        check(lay.Count == 4 && lay.Keys.All(x => t.Cold(x.Slot) is { Medical.Dead: true }) && world.View is not null,
            $"director: the player, four dead bodies and a camera are in place ({lay.Count} bodies)");
        if (lay.Count < 4) return;

        bool playerLifts = false;
        probe.Slow.Enqueue(w =>
        {
            var pc = w.Characters.Cold(player.Slot)!;
            var beacon = pc.Inventory!.All().First(i => i.Record == SanitationCrew.Ids.ItemBeacon);
            director.Call(w, player, beacon, pc.Inventory);
            playerLifts = carry.BeginPickUp(w, player.Slot, B);   // someone else picks a target up while the crew comes
        });
        Run(12);
        var units = Enumerable.Range(0, t.HighWater).Where(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot)
            .Select(i => new CharacterId(i, t.Previous[i].Generation)).ToList();
        check(playerLifts, "director: the player's lift of body B starts");
        check(director.Working && units.Count == 4 && CrewSet.Current.Count == 4 && units.All(CrewSet.Current.HasId),
            $"director: the call spawned 4 units, all in the crew set ({units.Count} units, crew set {CrewSet.Current.Count})");
        check(!t.Cold(player.Slot)!.Inventory!.All().Any(i => i.Record == SanitationCrew.Ids.ItemBeacon), "director: the one-use beacon was taken");
        if (units.Count != 4) return;

        // A unit that leaves the world by another hand (here: removed outright) leaves the crew set at the next step.
        var gone = units[3];
        probe.Slow.Enqueue(w => w.Characters.Remove(gone));
        Run(12);
        check(!CrewSet.Current.HasId(gone) && CrewSet.Current.Count == 3, $"director: a unit gone from the world drops out of the crew set ({CrewSet.Current.Count} left)");

        int ticks = 0;
        while (director.Working && ticks++ < 9000) Run(1);
        var job = director.LastJob;
        check(!director.Working, $"director: the job finished ({ticks} ticks; carried {job.Carried}, bagged {job.Bagged}, vanished {job.Vanished}, skipped {job.Skipped})");
        check(!t.IsAlive(A) && !t.IsAlive(C), "director: bodies A (on screen) and C (off screen) were collected");
        check(job.Carried >= 1 && job.Carried + job.Bagged == 2 && job.Vanished == 0, "director: one or more carried, the rest bagged, none vanished");
        check(t.IsAlive(B) && t.Cold(B.Slot)!.CarriedBy == player && t.Cold(player.Slot)!.Carrying == B,
            "director: body B, lifted by the player during the job, is left with the player (never bagged, the player never made to let go)");
        check(t.IsAlive(D) && t.Cold(D.Slot)!.CarriedBy.IsNone, "director: body D, whose lift another mod refuses, is left (never bagged)");
        check(job.Skipped == 2, $"director: B and D are the two skipped ({job.Skipped})");
        var ours = world.GroundItems.All.Where(g => DroppedGear.ById.TryGetValue(g.Id, out var rec) && rec.Mod).ToList();
        float Near(Vector3 p, Vector3 q) => Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(q.X, q.Z));
        var bell = ours.FirstOrDefault(g => g.Item.Record == SanitationCrew.Ids.ItemBell);
        check(bell is not null && Near(bell.Position, lay[A]) <= 20,
            $"director: carried body A's gear lies where A lay (bell {(bell is null ? "not on the ground" : $"{Near(bell.Position, lay[A]):0} units from A's spot")})");
        check(ours.All(g => Near(g.Position, lay[A]) <= 20 || Near(g.Position, lay[C]) <= 20), $"director: every dropped item ({ours.Count}) lies by A or C, none at the exit");
        bool noUnits = !Enumerable.Range(0, t.HighWater).Any(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot);
        check(noUnits && CrewSet.Current.Count == 0 && ClockHold.Reserved.Count == 0, "director: at the end no unit is left, the crew set and the held clocks are empty");
        check(messages.Contains(Words.Done(Crew.Robots, 2)), $"director: '{Words.Done(Crew.Robots, 2)}' posted");

        // A call whose only body is gone before the crew comes: the item comes back, "nothing to collect", no "0 remains collected".
        CharacterId E = default;
        probe.Slow.Enqueue(w =>
        {
            Removal.Remove(w, carry, D, dropGear: false);   // the vetoed body from the job: E must be the only one
            SanitationCrew.Game.InventoryAdd.Add(w.Characters.Cold(player.Slot)!.Inventory!, data.Items.Create(SanitationCrew.Ids.ItemBeacon)!);
            E = TestCorpses.Spawn(w, pop, call + new Vector3(-50, 0, 0), 1)[0];
        });
        Run(150);
        messages.Clear();
        probe.Slow.Enqueue(w =>
        {
            var pc = w.Characters.Cold(player.Slot)!;
            director.Call(w, player, pc.Inventory!.All().First(i => i.Record == SanitationCrew.Ids.ItemBeacon), pc.Inventory);
            Removal.Remove(w, carry, E, dropGear: false);
        });
        Run(5);
        check(!director.Working && t.Cold(player.Slot)!.Inventory!.All().Any(i => i.Record == SanitationCrew.Ids.ItemBeacon) && messages.Contains(Words.Nothing)
            && !messages.Contains(Words.Done(Crew.Robots, 0)), $"director: a call whose bodies are gone before the crew comes gives the beacon back [{string.Join(" | ", messages)}]");

        // A fault after the spawn (here the body-file lookup throws): no unit stays, the beacon comes back, the next call still works.
        var faulty = new Director(pop, carry, null, null, data, false, _ => throw new InvalidOperationException("test fault"));
        CharacterId F = default;
        probe.Slow.Enqueue(w => F = TestCorpses.Spawn(w, pop, call + new Vector3(-50, 0, 0), 1)[0]);
        Run(150);
        messages.Clear();
        bool threw = false;
        probe.Slow.Enqueue(w =>
        {
            var pc = w.Characters.Cold(player.Slot)!;
            faulty.Call(w, player, pc.Inventory!.All().First(i => i.Record == SanitationCrew.Ids.ItemBeacon), pc.Inventory);
            try { faulty.SlowWorld(w); } catch { threw = true; }   // the engine would run it next: it must never throw
            messages.AddRange(w.TakeMessages());
        });
        Run(2);
        bool robotsLeft = Enumerable.Range(0, t.HighWater).Any(i => t.Previous[i].Alive && t.Cold(i)?.RecordId == SanitationCrew.Ids.CharRobot);
        check(!threw && !faulty.Working && !robotsLeft && CrewSet.Current.Count == 0 && t.IsAlive(F)
            && t.Cold(player.Slot)!.Inventory!.All().Any(i => i.Record == SanitationCrew.Ids.ItemBeacon) && messages.Contains(Words.NoCrew),
            $"director: a fault after the spawn ends the job cleanly (no throw, no unit left, beacon back, '{Words.NoCrew}') [{string.Join(" | ", messages)}]");
        probe.Slow.Enqueue(w => Removal.Remove(w, carry, F, dropGear: false));
        Run(1);

        // A world change: the crew set never outlives its world (a reused slot of the next world would be untouchable).
        probe.Slow.Enqueue(w => CrewSet.Set(w, [player]));
        Run(1);
        using (var other = new World(new WorldSettings { Seed = 12, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk, []))
        {
            bool had = CrewSet.Current.Count == 1;
            director.Inputs(other, []);
            check(had && CrewSet.Current.Count == 0, "director: a world change (Inputs from another world) clears the crew set");
        }
        probe.Slow.Enqueue(w => CrewSet.Set(w, [player]));
        Run(1);
        bool hadAgain = CrewSet.Current.Count == 1;
        _ = new Director(pop, carry, null, null, data, false, _ => false);
        check(hadAgain && CrewSet.Current.Count == 0, "director: a new Director (a new or loaded world) starts with an empty crew set");
    }

    static void SpawnCrews(Action<bool, string> check, PopulationData data, PopulationSystem pop, Meitou.Simulation.Carrying.CarrySystem carry, World world, Probe probe)
    {
        world.Player.Faction = data.Relations.IndexOf(Meitou.Data.Gameplay.FactionData.PlayerId);
        for (int i = 0; i < 30; i++) Compat.Tick(world);
        int faction = data.Relations.IndexOf(SanitationCrew.Ids.Faction);
        check(faction >= 0, $"our faction {SanitationCrew.Ids.Faction} is in the relations table (index {faction})");
        var rows = new[] { SanitationCrew.Tasks.LiftPersonPlayerOrder, SanitationCrew.Tasks.TakeIntruderOutsideTown, SanitationCrew.Tasks.TravelToTargetPackage };
        for (int crew = 0; crew < SanitationCrew.Ids.Characters.Length; crew++)
        {
            IReadOnlyList<CharacterId> ids = [];
            string record = SanitationCrew.Ids.Characters[crew];
            probe.Slow.Enqueue(w => ids = pop.SpawnSandboxSquad(w, record, new Vector2(1000 + 500 * crew, 1000), [new(0, 0), new(30, 0)], 0, 0, faction >= 0 ? faction : null));
            Compat.Tick(world);
            var colds = ids.Select(id => Alive(world, id) ? world.Characters.Cold(id.Slot) : null).ToList();
            check(ids.Count == 2 && colds.All(x => x is not null), $"{record}: 2 units spawned at tick {world.Tick}");
            var missing = colds.Where(x => x is not null).SelectMany(x => rows.Where(r => !TaskStart.Eligible(world, x!, r))).Distinct().ToList();
            check(missing.Count == 0 && colds.All(x => x is not null && Meitou.Simulation.Carrying.CarrySystem.CanCarry(world, x)),
                $"{record}: every unit can carry and run the rows {string.Join(", ", rows)}{(missing.Count > 0 ? $" (not eligible: {string.Join(", ", missing)})" : "")}");
            if (ids.Count == 2 && colds.All(x => x is not null)) LiftCheck(check, record, pop, carry, world, probe, ids, new Vector3(1000 + 500 * crew + 40, 300, 1060));
        }
    }

    static void LiftCheck(Action<bool, string> check, string record, PopulationSystem pop, Meitou.Simulation.Carrying.CarrySystem carry, World world, Probe probe,
        IReadOnlyList<CharacterId> crew, Vector3 at)
    {
        var t = world.Characters;
        foreach (var id in crew) { Compat.Engage(t.Cold(id.Slot)!); t.Cold(id.Slot)!.SpeedOverride = Rules.Speed; }   // as the Director sets them
        IReadOnlyList<CharacterId> bodies = [];
        probe.Slow.Enqueue(w => bodies = TestCorpses.Spawn(w, pop, at, 2));
        for (int i = 0; i < 5; i++) Compat.Tick(world);
        var dead = bodies.Where(b => Alive(world, b) && t.Cold(b.Slot) is { Medical.Dead: true, DiedTick: >= 0 }).ToList();
        check(bodies.Count == 2 && dead.Count == 2, $"{record}: test corpses spawned and dead after one blow on the vital torso part ({dead.Count} of {bodies.Count} dead, part {(bodies.Count > 0 && t.Cold(bodies[0].Slot)?.Medical is { } bm ? TestCorpses.VitalPart(bm) : "?")})");
        if (dead.Count < 2) return;
        // The guard: a body in the CrewSet is never lifted, by anyone (here by a crew unit itself, so only the guard can refuse it: the body is liftable).
        bool refused = false, started = false;
        probe.Slow.Enqueue(w =>
        {
            CrewSet.Set(w, [.. crew, dead[1]]);
            // Only the guard can refuse here: the unit can carry and the corpse can be lifted.
            refused = Meitou.Simulation.Carrying.CarrySystem.CanCarry(w, w.Characters.Cold(crew[1].Slot)!) && Meitou.Simulation.Carrying.CarrySystem.CanBeLifted(w.Characters.Cold(dead[1].Slot)!)
                && !carry.BeginPickUp(w, crew[1].Slot, dead[1]);
            CrewSet.Set(w, crew);
            started = carry.BeginPickUp(w, crew[0].Slot, dead[0]);
        });
        Compat.Tick(world);
        check(refused, $"{record}: guard refuses to lift a body in the crew set (a liftable corpse stood in for a downed unit)");
        check(started, $"{record}: a crew unit's own lift of a corpse starts (the guard lets it through)");
        if (!started) return;
        int ticks = 0;
        while (ticks++ < 600 && !(t.Cold(crew[0].Slot)!.Carrying == dead[0] && t.Previous[crew[0].Slot].Task != (byte)CharacterTask.PickUp)) Compat.Tick(world);
        var c0 = t.Cold(crew[0].Slot)!;
        check(c0.Carrying == dead[0] && t.Cold(dead[0].Slot)!.CarriedBy == crew[0],
            $"{record}: the unit walked to the body and has it on its shoulder after {ticks} ticks (task {(CharacterTask)t.Previous[crew[0].Slot].Task})");
        // The lift probe before a bag (Director.Assign, LiftChoice.Probe): BeginPickUp, then TaskStart.End the same serial step. Nothing may stay attached.
        bool probed = false;
        probe.Slow.Enqueue(w =>
        {
            probed = carry.BeginPickUp(w, crew[1].Slot, dead[1]);
            if (probed) TaskStart.End(w, crew[1].Slot, TaskEnd.Stopped);
        });
        for (int i = 0; i < 90; i++) Compat.Tick(world);
        var c1 = t.Cold(crew[1].Slot)!;
        check(probed && c1.Carrying.IsNone && c1.CarryTarget.IsNone && t.Cold(dead[1].Slot)!.CarriedBy.IsNone && t.Previous[crew[1].Slot].Task != (byte)CharacterTask.PickUp,
            $"{record}: a lift probe ended in its own step leaves nothing attached and the unit not lifting (3 s later: task {(CharacterTask)t.Previous[crew[1].Slot].Task})");
        probe.Slow.Enqueue(w => { carry.LetGo(w, crew[0].Slot); Removal.Remove(w, carry, dead[0], dropGear: false); Removal.Remove(w, carry, dead[1], dropGear: false); });
        Compat.Tick(world);
        check(!Alive(world, dead[0]) && t.Cold(crew[0].Slot)!.Carrying.IsNone, $"{record}: the carried body is removed and the unit carries nothing");
    }
}
