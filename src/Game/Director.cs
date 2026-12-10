using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using SanitationCrew.Core;

namespace SanitationCrew.Game;

/// <summary>The crew's whole job (spec §5): pending calls, spawn, per-unit work, exit and despawn. Saved (IModSaveData) and hashed.</summary>
public sealed class Director : ITickSystem, IModSaveData, IStateHashed
{
    internal static Director? Current;

    readonly PopulationSystem pop;
    readonly CarrySystem? carry;
    readonly BodySystem? body;
    readonly AnimationSystem? anim;
    readonly PopulationData data;
    readonly bool raidCommander;
    readonly Func<Crew, bool> hasBodyFile;

    /// <summary>One per world (the system factory). The crew set and the held clocks are shared statics: a new world starts with none.</summary>
    public Director(PopulationSystem pop, CarrySystem? carry, BodySystem? body, AnimationSystem? anim, PopulationData data, bool raidCommander, Func<Crew, bool> hasBodyFile)
    {
        (this.pop, this.carry, this.body, this.anim, this.data, this.raidCommander, this.hasBodyFile) = (pop, carry, body, anim, data, raidCommander, hasBodyFile);
        ResetShared();
    }

    static void ResetShared() { CrewSet.Clear(); ClockHold.Reserved.Clear(); }

    const int StepTicks = 5, WatchTicks = 30, HealTicks = 300, ExitCheckTicks = 300;
    const float Reach = 25, ExitReach = 150;

    enum StepKind { Idle, WalkToBody, Lift, Carry, Kneel, Leave }

    sealed class Target(CharacterId id, string record, Vector3 lay, double diedHour)
    {
        public readonly CharacterId Id = id;
        public readonly string Record = record;
        public readonly Vector2 At = XZ(lay);
        public readonly double DiedHour = diedHour;
        /// <summary>Where the body lay (spec §4 "Drop where they lay"): updated when a unit reaches it on the ground.</summary>
        public Vector3 Lay = lay;
        /// <summary>The severed limbs (ground item ids) nearer this body than any other (spec §3).</summary>
        public readonly List<int> Limbs = [];
        public bool Taken, Done, Skipped;
        public int Refuser = -1;
    }

    sealed class Unit(CharacterId id, int index)
    {
        public readonly CharacterId Id = id;
        public readonly int Index = index;
        public StepKind Step;
        public Target? Target;
        public long Since, WrongSince = -1;
        public double Finish;
        /// <summary>The gear sweep and the line for the current body have run (on reaching it).</summary>
        public bool Worked;
        /// <summary>Refused bodies this unit cannot lift itself (it could not carry when it looked): left for others.</summary>
        public readonly HashSet<CharacterId> Pass = [];
    }

    sealed class Job
    {
        public Vector2 Call, Exit;
        public long ExitChecked;
        public int SquadId = -1, Carried, Bagged, Vanished, Skipped;
        public bool Announced;
        public readonly List<Unit> Units = [];
        public List<Target> Targets = [];
        public List<Vector2> Points = [];
    }

    Options o = Options.Current;
    SaveState state = new();
    Job? job;
    /// <summary>What a call took, so a failed spawn gives it back (spec §5.1: the item is never charged for nothing).</summary>
    sealed record Charge(CostMode Mode, CharacterId Caller, Inventory? Root, ItemInstance? Item, long Money, double CooldownBefore);

    sealed record PendingCall(Vector2 At, List<CharacterId> Bodies, List<int> Limbs, Charge Charge);

    PendingCall? pendingCall;
    readonly RaidWatch raids = new();
    List<SavedBody>? loadedRemaining;
    List<GearRecord>? loadedGear;
    bool first = true, allied, abortPending;
    World? lastWorld;
    readonly HashSet<string> faultsLogged = [];
    int faults;

    /// <summary>The last finished job's counts (the sim check reads them).</summary>
    internal (int Carried, int Bagged, int Vanished, int Skipped) LastJob { get; private set; }
    internal bool Working => job is not null || pendingCall is not null;

    /// <summary>F10 row 1 (window thread reads it).</summary>
    internal volatile string Status = "Sanitation Crew: idle";

    int Faction => data.Relations.IndexOf(Ids.Faction);
    static Vector2 XZ(Vector3 v) => new(v.X, v.Z);
    static float Dist(Vector3 a, Vector3 b) => Vector2.Distance(XZ(a), XZ(b));

    // ---- calls ----

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        try
        {
            o = Options.Current;
            if (lastWorld is not null && !ReferenceEquals(lastWorld, world)) { job = null; pendingCall = null; }   // another world's job: its units are not here
            lastWorld = world;
            if (!ReferenceEquals(DroppedGear.World, world)) { DroppedGear.Reset(world); ResetShared(); }
            foreach (var c in commands)
                switch (c)
                {
                    case CallCrewCommand call: CallFromVerb(world, call.Caller); break;
                    case TestCorpsesCommand test: TestCorpses.Spawn(world, pop, test.At, test.Count); break;
                }
        }
        catch (Exception e) { Fault("inputs", e); abortPending = true; }   // units are removed in SlowWorld only
    }

    void CallFromVerb(World world, CharacterId caller)
    {
        var t = world.Characters;
        if (!t.TryResolveNext(caller, out int s) || t.Cold(s) is not { IsPlayer: true, Inventory: { } root }) return;
        var item = root.All().FirstOrDefault(i => Ids.ItemIndex(i.Record) >= 0 && !i.LockedOn);   // a locked item is not used (as the right-click, HeldItems.cs:614)
        if (item is null) { world.Post(Words.NeedItem); return; }
        Call(world, caller, item, root);
    }

    /// <summary>A crew item used by <paramref name="caller"/> (spec §5.1): survey, refuse (item kept) or charge, post, queue for the next SlowWorld.</summary>
    internal void Call(World world, CharacterId caller, ItemInstance item, Inventory root)
    {
        o = Options.Current;
        int kind = Ids.ItemIndex(item.Record);
        if (job is not null || pendingCall is not null) { world.Post(Words.Busy); return; }
        var t = world.Characters;
        if (kind < 0 || !t.TryResolveNext(caller, out int s)) return;
        var at = XZ(t.Next[s].Position);
        raids.Update(world, pop, data, o, raidCommander, null);
        var found = Survey.Run(world, data, at, o.Range, o, raids.Views, raidCommander);
        int n = found.Bodies.Count;
        if (n == 0)
        {
            world.Post(Words.Nothing);
            SanitationCrewMod.Log($"call at ({at.X:0},{at.Y:0}): nothing to collect; left [{string.Join(", ", found.Skipped.Select(kv => $"{kv.Key} {kv.Value}"))}]");
            return;
        }
        long cost = Rules.Cost(n, o.CatsPerBody);
        switch (Rules.CostRefusal(o.Cost, world.GameHours, state.CooldownEndHours, world.Player.Money, cost))
        {
            case "cooldown": world.Post(Words.Cooldown(state.CooldownEndHours - world.GameHours)); return;
            case "money": world.Post(Words.NoMoney(cost, n, world.Player.Money)); return;
        }
        var charge = new Charge(o.Cost, caller, null, null, 0, state.CooldownEndHours);
        switch (o.Cost)
        {
            case CostMode.OneUse: if (root.RemoveOne(item)) charge = charge with { Root = root, Item = item }; break;
            case CostMode.ReusableCooldown: state.CooldownEndHours = world.GameHours + o.CooldownHours; break;
            case CostMode.ReusablePerBody: world.Player.Money -= cost; charge = charge with { Money = cost }; break;
        }
        bool cap = o.Gear == GearMode.DropWhereTheyLay && Removal.Capped(world) + found.Items > world.GroundItems.Limit;
        world.Post(Words.Call((ItemKind)kind, o.Crew, n, cap));
        state.Calls++;
        pendingCall = new PendingCall(at, found.Bodies, found.Limbs, charge);
        SanitationCrewMod.Log($"call at ({at.X:0},{at.Y:0}): {n} bodies; left [{string.Join(", ", found.Skipped.Select(kv => $"{kv.Key} {kv.Value}"))}]");
    }

    // ---- tick ----

    public void SlowWorld(World world)
    {
        try { Tick(world); }
        catch (Exception e)
        {
            Fault("slow world", e);
            try { Abort(world); } catch (Exception e2) { Fault("ending the job", e2); job = null; pendingCall = null; ResetShared(); }
        }
    }

    void Tick(World world)
    {
        lastWorld = world;
        if (abortPending) { abortPending = false; Abort(world); }
        if (first) { first = false; AdoptSaved(world); }
        if (!allied) { allied = true; MakeAllies(); }
        if (world.Tick % WatchTicks == 0)
        {
            raids.Update(world, pop, data, o, raidCommander, (town, range) => Survey.Run(world, data, town, range, o, raids.Views, raidCommander).Bodies.Count);
            UpdateStatus(world);
        }
        if (pendingCall is { } call) { pendingCall = null; Start(world, call); }
        if (job is { } j)
        {
            if (world.Tick % StepTicks == 0) Step(world, j);
            if (world.Tick % HealTicks == 0 && job is { } still) Heal(world, still);
        }
    }

    /// <summary>Every faction's view of the crew, and theirs of everyone, to 60 (ally, ≥ 50). Add, not Set (counted change, research 05 Q5.12), but on the
    /// games that count changes per load (RelationsCountedPerLoad, modern builds) Set.</summary>
    void MakeAllies()
    {
        var rel = data.Relations;
        int c = Faction;
        if (c < 0) { SanitationCrewMod.LogError($"faction {Ids.Faction} not found: is {Ids.File} enabled?"); return; }
        for (int f = 0; f < rel.Count; f++)
        {
            if (f == c) continue;
#if MEITOU_MODERN
            if (RelationsCountedPerLoad)
            {
                SetAsAdd(rel, f, c, 60);
                SetAsAdd(rel, c, f, 60);
                continue;
            }
#endif
            rel.Add(f, c, 60 - rel.Get(f, c));
            rel.Add(c, f, 60 - rel.Get(c, f));
        }
    }

#if MEITOU_MODERN
    /// <summary>
    /// The game counts relation changes per loaded game (<c>FactionRelations.RestartChanges</c>, 0.22.2-nightly.20261123 on: a load starts the count
    /// at 0 while the table, part of the game data, keeps the session's values). A counted Add then counts only in the session's first world (the
    /// next ones find the crew's 60 already there), so the state hash of the first load and of every later one would differ (mod-check: "DIFFERS
    /// from tick 1, AggroSystem"). On those games the crew's relations are written as a save writes them, uncounted (the same values in every world).
    /// </summary>
    static readonly bool RelationsCountedPerLoad =
        typeof(Meitou.Data.Gameplay.FactionRelations).GetMethod("RestartChanges", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public, Type.EmptyTypes) is not null;

    /// <summary><c>Set</c> to the cell <c>Add</c> writes: a change asked of the player's row goes to the other side's (FactionRelations.Add).</summary>
    static void SetAsAdd(Meitou.Data.Gameplay.FactionRelations rel, int a, int b, float value)
    {
        if (a == rel.PlayerFaction && a >= 0) (a, b) = (b, a);
        if (a != b) rel.Set(a, b, Math.Clamp(value, -100, 100));
    }
#endif

    void Start(World world, PendingCall call)
    {
        var t = world.Characters;
        var at = call.At;
        var targets = new List<Target>();
        foreach (var id in call.Bodies)
            if (t.TryResolveNext(id, out int b) && t.Cold(b) is { Medical.Dead: true } bc)
                targets.Add(new Target(id, bc.RecordId, t.Next[b].Position, Rules.DiedHour(world.GameHours, world.Tick, bc.DiedTick, world.TickSeconds)));
        if (targets.Count == 0) { Refund(world, call.Charge); world.Post(Words.Nothing); return; }   // every body went in the tick between
        var spawn = Spots.Offscreen(world, data, at, SanitationCrewMod.Log);
        int n = Rules.Units(targets.Count, o.BodiesPerUnit, o.MaxUnits);
        var offsets = Enumerable.Range(0, n).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / n), MathF.Sin(i * MathF.Tau / n)) * 30f).ToList();
        IReadOnlyList<CharacterId> ids;
        try { ids = pop.SpawnSandboxSquad(world, Ids.Characters[(int)o.Crew], spawn, offsets, 0, 0, Faction >= 0 ? Faction : null); }
        catch (Exception e) { SanitationCrewMod.LogError($"spawn failed: {e.Message}"); NoCrew(world, call.Charge); return; }
        try { Begin(world, call, targets, spawn, ids); }
        catch
        {
            // The units exist but the job does not: none may stay in the world (outside the crew set they could be hurt), and the call is given back.
            job = null;
            ResetShared();
            foreach (var id in ids)
                try { if (t.TryResolveNext(id, out int s) && t.Cold(s) is { } c) RemoveUnit(world, s, c, null); } catch { }
            NoCrew(world, call.Charge);
            throw;   // to SlowWorld's fault handler (logged once)
        }
    }

    void Begin(World world, PendingCall call, List<Target> targets, Vector2 spawn, IReadOnlyList<CharacterId> ids)
    {
        var t = world.Characters;
        var at = call.At;
        var j = new Job { Call = at, Exit = spawn, ExitChecked = world.Tick, Targets = targets, Points = [.. targets.Select(x => x.At)] };
        var limbAt = call.Limbs.Select(id => world.GroundItems.Find(id)).ToList();
        var owners = Rules.LimbOwners([.. limbAt.Select(g => g is null ? new Vector2(float.NaN) : new Vector2(g.Position.X, g.Position.Z))], j.Points);
        for (int i = 0; i < owners.Length; i++) if (limbAt[i] is not null && owners[i] >= 0) targets[owners[i]].Limbs.Add(call.Limbs[i]);
        double walkIn = Vector2.Distance(spawn, at) / Rules.Speed;
        CharacterCold? firstCold = null;
        bool fixedLook = hasBodyFile(o.Crew);
        for (int i = 0; i < ids.Count; i++)
        {
            if (!t.TryResolveNext(ids[i], out int s) || t.Cold(s) is not { } c) continue;
#if MEITOU_MODERN
            AiHold.Hold(c);                      // the AI leaves it alone: Engaged where the game has it, else every walk is a move order (AiHold)
#else
            c.Engaged = true;                    // the AI leaves it alone (CharacterTable.cs:443, AiSystem.Holds)
#endif
            c.SpeedOverride = Rules.Speed;       // 5.5 m/s whatever the record's strength (plan §1.6)
            if (firstCold is null) { firstCold = c; j.SquadId = c.SquadId; }
            else if (!fixedLook && firstCold.Appearance is { } look) c.Appearance = look;   // same face without a body file
            j.Units.Add(new Unit(ids[i], i) { Finish = walkIn });
        }
        if (j.Units.Count == 0)
        {
            SanitationCrewMod.LogError($"spawn of {Ids.Characters[(int)o.Crew]} gave {ids.Count} ids and no unit");
            NoCrew(world, call.Charge);
            return;
        }
        CrewSet.Set(world, j.Units.Select(u => u.Id));
        job = j;
        SanitationCrewMod.Log($"crew of {j.Units.Count} {o.Crew} at ({spawn.X:0},{spawn.Y:0}) for {targets.Count} bodies");
    }

    void Step(World world, Job j)
    {
        var t = world.Characters;
        if (world.Tick - j.ExitChecked >= ExitCheckTicks)
        {
            j.ExitChecked = world.Tick;
            if (!Spots.StillHidden(world, j.Exit)) j.Exit = Spots.Offscreen(world, data, j.Call, SanitationCrewMod.Log);
        }
        foreach (var u in j.Units.ToList())
        {
            if (!t.TryResolveNext(u.Id, out int s) || t.Cold(s) is not { } c)
            {
                if (u.Target is { } lost) { lost.Taken = false; ClockHold.Reserved.Remove(lost.Id); }
                j.Units.Remove(u);
                CrewSet.Set(world, j.Units.Select(x => x.Id));   // its slot may be reused by anyone: never leave it untouchable
                continue;
            }
            var pos = t.Next[s].Position;
            var task = (CharacterTask)t.Next[s].Task;
            double age = (world.Tick - u.Since) * world.TickSeconds;
            if (u.Step is (StepKind.WalkToBody or StepKind.Lift or StepKind.Carry or StepKind.Kneel) && !StillOurs(world, u))
            {
                // Spec §3: a body someone else picked up, or that was put in a bed or a cage, is never collected (and its carrier never made to let go).
                if (task == CharacterTask.PickUp) TaskStart.End(world, s, TaskEnd.Stopped);
                if (c.Carrying == u.Target!.Id) carry?.LetGo(world, s);
                c.ActionClip = null;
                SanitationCrewMod.Log($"{u.Target.Record} was taken by someone else or put in a bed or cage: left");
                Skip(j, u.Target);
                u.Target = null; u.Step = StepKind.Idle; u.Since = world.Tick;
                continue;
            }
            switch (u.Step)
            {
                case StepKind.Idle:
                    Assign(world, j, u, s, pos);
                    break;
                case StepKind.WalkToBody:
                    if (BodyAt(world, u) is not { } bp) { Vanished(world, j, u); break; }
                    if (Dist(pos, bp) <= Reach || (task == CharacterTask.Idle && Walker.Ended(world, s, c)) || age > 45) BeginKneel(world, j, u, s, c, bp, task);
                    else Keep(world, u, task, CharacterTask.GoTo, () => Walker.Walk(world, s, bp));
                    break;
                case StepKind.Lift:
                    if (BodyAt(world, u) is not { } lp) { Vanished(world, j, u); break; }
                    if (!u.Worked && (Dist(pos, lp) <= Reach || c.Carrying == u.Target!.Id)) Reached(world, j, u, lp, onGround: c.Carrying != u.Target!.Id);
                    if (c.Carrying == u.Target!.Id && task != CharacterTask.PickUp)
                    {
                        Walker.Walk(world, s, j.Exit);
                        u.Step = StepKind.Carry; u.Since = world.Tick;
                    }
                    else if (task != CharacterTask.PickUp || age > 45)
                    {
                        if (task == CharacterTask.PickUp) TaskStart.End(world, s, TaskEnd.Stopped);
                        Walker.Walk(world, s, lp);
                        u.Step = StepKind.WalkToBody; u.Since = world.Tick;
                    }
                    break;
                case StepKind.Carry:
                    if (BodyAt(world, u) is not { } cp) { Vanished(world, j, u); break; }
                    if (c.Carrying != u.Target!.Id) { Walker.Walk(world, s, cp); u.Step = StepKind.WalkToBody; u.Since = world.Tick; break; }   // it fell off: bag it
                    bool there = Vector2.Distance(XZ(pos), j.Exit) <= ExitReach || (task == CharacterTask.Idle && c.WalkEnd == WalkEnd.Finished);
                    if (there || (age > 3 && Spots.StillHidden(world, XZ(pos)))) { carry?.LetGo(world, s); Collect(world, j, u, carried: true); }
                    else if (age > 90) { carry?.LetGo(world, s); BeginKneel(world, j, u, s, c, pos, task); }
                    else Keep(world, u, task, CharacterTask.GoTo, () => Walker.Walk(world, s, j.Exit));
                    break;
                case StepKind.Kneel:
                    if (BodyAt(world, u) is null) { c.ActionClip = null; Vanished(world, j, u); break; }
                    if (age >= Rules.KneelSeconds) { c.ActionClip = null; Collect(world, j, u, carried: false); }
                    break;
                case StepKind.Leave:
                    if (age > 60 || (age > 2 && Spots.StillHidden(world, XZ(pos))))
                    {
                        j.Units.Remove(u);
                        RemoveUnit(world, s, c, u);
                        CrewSet.Set(world, j.Units.Select(x => x.Id));
                    }
                    else Keep(world, u, task, CharacterTask.GoTo, () => Walker.Walk(world, s, j.Exit));
                    break;
            }
        }
        if (!j.Announced && j.Targets.All(x => x.Done)) Announce(world, j);
        if (j.Units.Count == 0) Finish(world, j);
    }

    void Assign(World world, Job j, Unit u, int s, Vector3 pos)
    {
        var t = world.Characters;
        var taken = new HashSet<int>();
        for (int i = 0; i < j.Targets.Count; i++)
            if (j.Targets[i] is { Done: true } or { Taken: true } || j.Targets[i].Refuser == u.Index || u.Pass.Contains(j.Targets[i].Id)) taken.Add(i);
        int k = Rules.Nearest(XZ(pos), j.Points, taken);
        if (k < 0)
        {
            if (j.Targets.All(x => x.Done)) { BeginLeave(world, j, u, s); return; }
            if (j.Units.Count == 1)   // nobody else can try the bodies this unit was refused
                foreach (var x in j.Targets.Where(x => !x.Done && !x.Taken && x.Refuser == u.Index)) Skip(j, x);
            u.Pass.Clear();           // a passed body is tried again once this unit can carry (fights end, arms heal)
            return;                   // others still work: wait
        }
        var tg = j.Targets[k];
        if (!t.TryResolveNext(tg.Id, out int b) || t.Cold(b) is not { } bc) { Gone(world, j, tg); return; }
        if (!Rules.StillOurs(!bc.CarriedBy.IsNone, false, bc.InSomething != HeldState.None))
        {
            SanitationCrewMod.Log($"{tg.Record} is carried or in a bed or cage: left");
            Skip(j, tg);
            return;
        }
        var bp = t.Next[b].Position;
        bool onScreen = world.View is { } v && MedicalClock.OnScreen(v, bp);
        var (work, cost) = Rules.Decide(u.Finish, Dist(pos, bp), Vector2.Distance(XZ(bp), j.Exit), onScreen, bc.Race?.Carriable == true, o.JobBudgetSeconds);
        // The unit's own ability first (CarrySystem.cs:76-77): a refusal only counts when this unit could carry.
        bool unitCanCarry = carry is not null && t.Cold(s) is { } uc && CarrySystem.CanCarry(world, uc);
        bool otherCanCarry = carry is not null && j.Units.Any(x => x != u && x.Index != tg.Refuser
            && t.TryResolveNext(x.Id, out int xs) && t.Cold(xs) is { } xc && CarrySystem.CanCarry(world, xc));
        var choice = Rules.Choose(work, unitCanCarry, otherCanCarry, CarrySystem.CanBeLifted(bc), tg.Refuser >= 0);
        switch (choice)
        {
            case LiftChoice.Pass: u.Pass.Add(tg.Id); return;   // another unit asks the lift; this one looks again next step
            case LiftChoice.Skip:
                SanitationCrewMod.Log($"{tg.Record}: its lift was refused and no other unit can carry: skipped");
                Skip(j, tg);
                return;
            case LiftChoice.Lift:
                if (carry!.BeginPickUp(world, s, tg.Id)) { Take(world, u, tg, cost); u.Step = StepKind.Lift; return; }
                Refused(j, u, tg);
                return;
            case LiftChoice.Probe:
                // Bagging a liftable body would bypass another mod's lift veto (GQ trials): ask the lift once, and end it at once if it starts. The
                // pick-up's start only stands the unit and sets its CarryTarget (CarrySystem.Approach); the body attaches at 0.4 of the lift clip in a
                // later tick (Lift), so ending it in this serial step leaves nothing attached; the end stops the unit idle (MovementSystem.Stop).
                if (!carry!.BeginPickUp(world, s, tg.Id)) { Refused(j, u, tg); return; }
                TaskStart.End(world, s, TaskEnd.Stopped);
                break;
        }
        Take(world, u, tg, cost);
        Walker.Walk(world, s, bp);
        u.Step = StepKind.WalkToBody;
    }

    void Take(World world, Unit u, Target tg, double cost)
    {
        u.Finish += cost; u.Target = tg; u.Since = world.Tick; u.WrongSince = -1; u.Worked = false;
        tg.Taken = true;
        ClockHold.Reserved.Add(tg.Id);
    }

    /// <summary>A lift that did not start although this unit could carry and the body could be lifted: another mod's veto (or any start failure).</summary>
    static void Refused(Job j, Unit u, Target tg)
    {
        if (Rules.OnRefused(tg.Refuser, u.Index) == VetoStep.Skip) Skip(j, tg); else tg.Refuser = u.Index;
        SanitationCrewMod.Log($"lift of {tg.Record} refused by unit {u.Index} (it could carry){(tg.Skipped ? ": skipped" : ": another unit tries")}");
    }

    /// <summary>Whether the unit's body is still for it to collect (Rules.StillOurs); a body that vanished is handled by the step.</summary>
    bool StillOurs(World world, Unit u)
    {
        var t = world.Characters;
        if (u.Target is not { } tg || !t.TryResolveNext(tg.Id, out int b) || t.Cold(b) is not { } bc) return true;
        return Rules.StillOurs(!bc.CarriedBy.IsNone, bc.CarriedBy == u.Id, bc.InSomething != HeldState.None);
    }

    void BeginKneel(World world, Job j, Unit u, int s, CharacterCold c, Vector3 bodyAt, CharacterTask task)
    {
        if (task != CharacterTask.Idle) TaskStart.End(world, s, TaskEnd.Stopped);
        if (anim is not null && anim.Library.IndexOf("medic") >= 0) c.ActionClip = "medic";
        u.Step = StepKind.Kneel; u.Since = world.Tick;
        if (!u.Worked) Reached(world, j, u, bodyAt, onGround: u.Target is { } tg && world.Characters.TryResolveNext(tg.Id, out int b) && world.Characters.Cold(b)!.CarriedBy.IsNone);
    }

    /// <summary>
    /// The unit is at its body (in reach, or its lift has begun, or it kneels): the fight's dropped gear round the body goes (spec §3), maybe a
    /// line, and a body still on the ground marks where it lay.
    /// </summary>
    void Reached(World world, Job j, Unit u, Vector3 bodyAt, bool onGround)
    {
        u.Worked = true;
        if (u.Target is not { } tg) return;
        if (onGround) tg.Lay = bodyAt;
        if (o.ClearDroppedGear) DroppedGear.Sweep(world, tg.Lay, tg.DiedHour);
        int turn = u.Index + j.Carried + j.Bagged;
        if (o.SpeechBubbles && turn % 3 == 0) { var lines = Words.Barks(o.Crew); world.Bark(u.Id, lines[turn % lines.Length]); }
    }

    void Collect(World world, Job j, Unit u, bool carried)
    {
        var tg = u.Target!;
        switch (Removal.Remove(world, carry, tg.Id, o.Gear == GearMode.DropWhereTheyLay, tg.Lay, u.Id))
        {
            case Removal.Outcome.Removed: if (carried) j.Carried++; else j.Bagged++; Limbs(world, tg); Done(tg); break;
            case Removal.Outcome.Gone: Gone(world, j, tg); break;
            case Removal.Outcome.Held: Skip(j, tg); break;   // someone else holds it now: never taken from them
        }
        u.Target = null; u.Step = StepKind.Idle; u.Since = world.Tick;
    }

    void Vanished(World world, Job j, Unit u)
    {
        if (u.Target is { } tg) Gone(world, j, tg);
        else j.Vanished++;
        u.Target = null; u.Step = StepKind.Idle;
    }

    /// <summary>Spec §5.3: a body that vanishes counts as collected, and its limbs still go.</summary>
    void Gone(World world, Job j, Target tg) { j.Vanished++; Limbs(world, tg); Done(tg); }

    /// <summary>The body's own limbs (nearest to it, spec §3) and any within 3 m that fell after the call.</summary>
    void Limbs(World world, Target tg)
    {
        if (!o.CollectLimbs) return;
        Removal.TakeLimbs(world, tg.Limbs);
        Removal.SweepLimbs(world, tg.Lay);
    }

    static void Done(Target tg) { tg.Done = true; tg.Taken = false; ClockHold.Reserved.Remove(tg.Id); }

    static void Skip(Job j, Target tg) { tg.Done = true; tg.Skipped = true; tg.Taken = false; j.Skipped++; ClockHold.Reserved.Remove(tg.Id); }

    Vector3? BodyAt(World world, Unit u) =>
        u.Target is { } tg && world.Characters.TryResolveNext(tg.Id, out int b) ? world.Characters.Next[b].Position : null;

    static void Keep(World world, Unit u, CharacterTask task, CharacterTask want, Action again)
    {
        if (task == want) { u.WrongSince = -1; return; }
        if (u.WrongSince < 0) { u.WrongSince = world.Tick; return; }
        if ((world.Tick - u.WrongSince) * world.TickSeconds >= 2) { again(); u.WrongSince = -1; }
    }

    void BeginLeave(World world, Job j, Unit u, int s)
    {
        if (!j.Announced) Announce(world, j);
        Walker.Walk(world, s, j.Exit);
        u.Step = StepKind.Leave; u.Since = world.Tick; u.Target = null;
    }

    void Announce(World world, Job j)
    {
        j.Announced = true;
        int n = j.Carried + j.Bagged + j.Vanished;
        state.Collected += n;
        world.Post(Words.Done(o.Crew, n));
        LastJob = (j.Carried, j.Bagged, j.Vanished, j.Skipped);
        SanitationCrewMod.Log($"done: carried {j.Carried}, bagged {j.Bagged}, vanished {j.Vanished}, skipped {j.Skipped}");
    }

    /// <summary>A unit leaves the world: anything it carries first (spec §5.5), then the unit (research 03 §5).</summary>
    void RemoveUnit(World world, int s, CharacterCold c, Unit? u)
    {
        var t = world.Characters;
        var live = new CharacterId(s, t.Next[s].Generation);
        if (!c.Carrying.IsNone)
        {
            var lay = u?.Target is { } tg && tg.Id == c.Carrying ? tg.Lay : t.Next[s].Position;
            Removal.Remove(world, carry, c.Carrying, o.Gear == GearMode.DropWhereTheyLay, lay, live);
        }
        world.Uniques.Left(live);
        t.Remove(live);
    }

    void Finish(World world, Job j)
    {
        if (!j.Announced) Announce(world, j);
        ResetShared();
        if (j.SquadId >= 0 && world.Squads.Find(j.SquadId) is { } sq && sq.Members.All(m => !world.Characters.TryResolveNext(m, out _))) world.Squads.Remove(j.SquadId);
        job = null;
    }

    /// <summary>Gives back what a call took (a failed spawn, or every body gone before the crew came).</summary>
    void Refund(World world, Charge ch)
    {
        state.Calls = Math.Max(0, state.Calls - 1);
        switch (ch.Mode)
        {
            case CostMode.ReusableCooldown: state.CooldownEndHours = ch.CooldownBefore; break;
            case CostMode.ReusablePerBody: world.Player.Money += ch.Money; break;
            case CostMode.OneUse when ch is { Root: { } root, Item: { } item }:
                if (root.All().Contains(item)) item.Quantity++;   // RemoveOne took one of a stack
                else if (!InventoryAdd.Add(root, item))            // the item itself: back in, else at the caller's feet
                {
                    var t = world.Characters;
                    var at = t.TryResolveNext(ch.Caller, out int s) ? t.Next[s].Position : Vector3.Zero;
                    world.GroundItems.Drop(item, at, 0);
                }
                break;
        }
    }

    void NoCrew(World world, Charge ch) { Refund(world, ch); world.Post(Words.NoCrew); }

    /// <summary>
    /// A fault in our tick (spec: never throw into the engine): each distinct error is logged once; the job ends here and now. SlowWorld only (it
    /// removes units): the units, the crew set, the held clocks; a call not yet started is given back.
    /// </summary>
    void Fault(string where, Exception e)
    {
        faults++;
        string key = $"{where}: {e.GetType().Name}: {e.Message}";
        if (faultsLogged.Count < 20 && faultsLogged.Add(key)) SanitationCrewMod.LogError($"{key}; the job is ended\n{e.StackTrace}");
    }

    void Abort(World world)
    {
        var j = job; job = null;
        if (pendingCall is { } p) { pendingCall = null; Refund(world, p.Charge); }
        if (j is not null)
        {
            var t = world.Characters;
            foreach (var u in j.Units)
                try { if (t.TryResolveNext(u.Id, out int s) && t.Cold(s) is { } c) { c.ActionClip = null; RemoveUnit(world, s, c, u); } }
                catch (Exception e) { Fault("removing a unit", e); }
            if (j.SquadId >= 0 && world.Squads.Find(j.SquadId) is { } sq && sq.Members.All(m => !t.TryResolveNext(m, out _))) world.Squads.Remove(j.SquadId);
        }
        ResetShared();
    }

    /// <summary>Weather and stray-damage backstop (plan §1.5): every 10 s every unit is healed (MedicalState.Hits.cs:14).</summary>
    void Heal(World world, Job j)
    {
        if (body is null) return;
        var t = world.Characters;
        foreach (var u in j.Units)
            if (t.TryResolveNext(u.Id, out int s) && t.Cold(s) is { Medical: { } m, Race: { } r }) m.Heal(new MedicalContext(body.Constants, body.Options, r));
    }

    void UpdateStatus(World world)
    {
        string near = world.ViewPosition is { } vp
            ? $"eligible near camera {Survey.Run(world, data, new Vector2(vp.X, vp.Z), o.Range, o, raids.Views, raidCommander).Bodies.Count}; " : "";
        string fault = faults > 0 ? $" ({faults} errors, see the log)" : "";
        Status = (job is { } j
            ? $"Sanitation Crew: {near}working: {j.Units.Count} units, {j.Targets.Count(x => !x.Done)} left, carried {j.Carried}, bagged {j.Bagged}, vanished {j.Vanished}, skipped {j.Skipped}"
            : $"Sanitation Crew: {near}idle; calls {state.Calls}, collected {state.Collected}") + fault;
    }

    // ---- save (spec §5.8) ----

    public void Write(Stream stream)
    {
        state.Remaining = [];
        if (lastWorld is { } w)
        {
            var t = w.Characters;
            // The died hour as the job took it (the clock hold has raised DiedTick since); a call not started yet reads it now.
            var bodies = (job?.Targets.Where(x => !x.Done).Select(x => (x.Id, (double?)x.DiedHour)) ?? []).Concat((pendingCall?.Bodies ?? []).Select(id => (id, (double?)null)));
            // A save is written between ticks, where Next is the stale buffer (CharacterTable.EndTick swaps them): read the last tick's state.
            foreach (var (id, died) in bodies)
                if (t.IsAlive(id) && t.Cold(id.Slot) is { } c)
                    state.Remaining.Add(new SavedBody(c.RecordId, t.Previous[id.Slot].Position, died ?? Rules.DiedHour(w.GameHours, w.Tick, c.DiedTick, w.TickSeconds)));
            state.Gear = DroppedGear.ForSave(w);
        }
        (state.RaidsNoticed, state.RaidsPhaseTwo) = raids.Export();
        SaveFile.Write(stream, state);
    }

    public void Read(Stream stream)
    {
        state = SaveFile.Read(stream, out var problem);
        if (problem is not null) SanitationCrewMod.LogError(problem);
        loadedRemaining = state.Remaining;
        loadedGear = state.Gear;
        raids.Import(state.RaidsNoticed, state.RaidsPhaseTwo);
    }

    /// <summary>First SlowWorld after a load: re-bind gear records; remove the saved job's bodies (same record, dead, within 3 m); say so.</summary>
    void AdoptSaved(World world)
    {
        if (loadedGear is { Count: > 0 } g) SanitationCrewMod.Log($"dropped-gear records re-bound: {DroppedGear.Rebind(world, g)} of {g.Count}");
        loadedGear = null;
        if (loadedRemaining is not { Count: > 0 } rem) { loadedRemaining = null; return; }
        var t = world.Characters;
        int removed = 0, held = 0;
        foreach (var sb in rem)
            for (int i = 0; i < t.HighWater; i++)
                if (t.Next[i].Alive && t.Cold(i) is { Medical.Dead: true } c && c.RecordId == sb.Record && Vector3.DistanceSquared(t.Next[i].Position, sb.At) <= 900)
                {
                    var at = t.Next[i].Position;
                    if (!c.CarriedBy.IsNone || c.InSomething != HeldState.None) { held++; break; }   // spec §3: someone has it now
                    // The rules a unit would have run (spec §3): the fight's gear by the saved died hour (DiedTick is not it: the clock hold raised it), limbs.
                    if (o.ClearDroppedGear && sb.DiedHour >= 0) DroppedGear.Sweep(world, at, sb.DiedHour);
                    if (o.CollectLimbs) Removal.SweepLimbs(world, at);
                    if (Removal.Remove(world, carry, new CharacterId(i, t.Next[i].Generation), o.Gear == GearMode.DropWhereTheyLay) == Removal.Outcome.Removed) removed++;
                    break;
                }
        state.Collected += rem.Count - held;   // a saved body with no match counts as collected
        state.Remaining = [];
        loadedRemaining = null;
        world.Post(Words.Away);
        SanitationCrewMod.Log($"after load: {removed} of {rem.Count} saved bodies found and removed{(held > 0 ? $", {held} held by someone and left" : "")}");
    }

    public void Hash(ref StateHasher h)
    {
        if (job is null && state.Calls == 0 && ClockHold.Reserved.Count == 0) return;
        h.Add(state.Calls); h.Add(state.Collected); h.Add(state.CooldownEndHours); h.Add(ClockHold.Reserved.Count);
        if (job is { } j)
        {
            h.Add(j.Units.Count);
            foreach (var u in j.Units) { h.Add(u.Id); h.Add((int)u.Step); }
            h.Add(j.Carried); h.Add(j.Bagged); h.Add(j.Vanished);
        }
    }
}
