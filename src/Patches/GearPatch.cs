using System.Numerics;
using HarmonyLib;
using Meitou.Simulation.Items;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>Postfix on GroundItems.Drop (GroundItems.cs:62): records the drop time and dropper.</summary>
static class GearPatch
{
    internal static void Install(Harmony h) => h.Patch(Hooks.Drop, postfix: new HarmonyMethod(typeof(GearPatch), nameof(AfterDrop)));

    static void AfterDrop(GroundItems __instance, ItemInstance item, Vector3 position)
    {
        try { DroppedGear.Recorded(__instance, item, position); }
        catch (Exception e) { SanitationCrewMod.LogError($"drop record: {e.Message}"); }
    }
}
