using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>
/// Nobody can fight, hit, shoot, knock out or lift a crew unit (spec §5.6, research 03 §3-4). Each patch passes everything that is not a crew unit
/// through untouched, so other mods' patches on the same members (GQ: Apply, BeginPickUp) keep working.
/// </summary>
static class Guard
{
    internal static void Install(Harmony h)
    {
        h.Patch(Hooks.Engage, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforeEngage)));
        h.Patch(Hooks.Apply, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforeApply)));
        h.Patch(Hooks.BoltHit, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforeBolt)));
        h.Patch(Hooks.ChooseTarget, postfix: new HarmonyMethod(typeof(Guard), nameof(AfterChooseTarget)));
        h.Patch(Hooks.FindFoe, postfix: new HarmonyMethod(typeof(Guard), nameof(AfterFindFoe)));
        h.Patch(Hooks.Strike, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforeStrike)));
        h.Patch(Hooks.BeginPickUp, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforePickUp)));
        h.Patch(Hooks.ApplyHit, prefix: new HarmonyMethod(typeof(Guard), nameof(BeforeHit)));
    }

    /// <summary>CombatSystem.cs:248: every fight start, the player's Attack order included. Refuse with a crew unit on either side.</summary>
    static bool BeforeEngage(CharacterId attacker, AttackOrder order, ref bool __result)
    {
        var crew = CrewSet.Current;
        if (!crew.HasId(order.Target) && !crew.HasId(attacker)) return true;
        __result = false;
        return false;
    }

    /// <summary>CombatSystem.Apply.cs:29: a blow that still lands (e.Target is a slot).</summary>
    static bool BeforeApply(in Effect e) => !(e.Kind == CombatSystem.BlowEffect && CrewSet.Current.HasSlot(e.Target));

    /// <summary>CombatSystem.Ranged.cs:728: a bolt hitting slot v (stray or turret).</summary>
    static bool BeforeBolt(int v) => !CrewSet.Current.HasSlot(v);

    /// <summary>CombatSystem.Targets.cs:38 (parallel, read only): never a crew unit as the target.</summary>
    static void AfterChooseTarget(ref int __result) { if (__result >= 0 && CrewSet.Current.HasSlot(__result)) __result = -1; }

    /// <summary>AggroSystem.cs:1190 (parallel, read only): no AI goal holds a crew unit as its foe.</summary>
    static void AfterFindFoe(ref CharacterId __result) { if (CrewSet.Current.HasId(__result)) __result = CharacterId.None; }

    /// <summary>CarrySystem.StealthKo.cs:202: target slot t.</summary>
    static bool BeforeStrike(int t) => !CrewSet.Current.HasSlot(t);

    /// <summary>CarrySystem.cs:330: nobody lifts a crew unit (our own units lifting corpses pass).</summary>
    static bool BeforePickUp(CharacterId body, ref bool __result)
    {
        if (!CrewSet.Current.HasId(body)) return true;
        __result = false;
        return false;
    }

    /// <summary>MedicalState.Hits.cs:124: the backstop for every hit path.</summary>
    static bool BeforeHit(MedicalState __instance) => !CrewSet.Current.HasMedical(__instance);
}
