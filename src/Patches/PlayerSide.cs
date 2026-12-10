using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>The player's two ways to call (spec §5.1): right-click one of our items (QuickMove prefix) and the corpse menu entry (Verbs postfix).</summary>
static class PlayerSide
{
    internal static void InstallItemUse(Harmony h) => h.Patch(Hooks.QuickMove, prefix: new HarmonyMethod(typeof(PlayerSide), nameof(BeforeQuickMove)));
    internal static void InstallVerb(Harmony h) => h.Patch(Hooks.Verbs, postfix: new HarmonyMethod(typeof(PlayerSide), nameof(AfterVerbs)));

    /// <summary>PlayerSystem.QuickMove (HeldItems.cs:609-616; QuickMoves.QuickMove from 0.17.3, QuickMoves.cs:25), serial in PlayerSystem.Inputs, also
    /// while paused. Its own checks, then ours; false = handled. Static with the game's parameter names, so it fits the instance method too.</summary>
    static bool BeforeQuickMove(World world, QuickMoveItem quick)
    {
        try
        {
            if (quick.Into != CharacterId.None || Ids.ItemIndex(quick.Item.Record) < 0 || Director.Current is not { } d) return true;
            var t = world.Characters;
            if (!t.TryResolveNext(quick.Character, out int s) || t.Cold(s) is not { IsPlayer: true, Inventory: { } root }) return true;
            var item = root.All().ElementAtOrDefault(quick.Item.Index);
            if (item is null || item.Record != quick.Item.Record || item.Section != quick.Item.Section) return true;
            if (item.LockedOn) return true;   // vanilla posts its locked message and does nothing (HeldItems.cs:614)
            // Ours from here: whatever Call does (it may have taken the item or the money before a throw), vanilla's QuickMove must not also run.
            try { d.Call(world, quick.Character, item, root); }
            catch (Exception e) { SanitationCrewMod.LogError($"item use: call failed: {e}"); }
            return false;
        }
        catch (Exception e) { SanitationCrewMod.LogError($"item use: {e.Message}"); return true; }
    }

    /// <summary>PlayerInterface.Verbs (ContextMenu.cs:89; modern: ContextMenuWindow.Verbs, ContextMenuWindow.cs:162; window thread): "Call the crew" on a
    /// dead person or a down animal; the sim does every check.</summary>
    static void AfterVerbs(object __instance, CharacterSnapshot target, List<(string Caption, Action Give)> __result)
    {
        try
        {
            // A person's snapshot carries BodyStatus.Dead; an animal's Body is null (WorldSnapshot.cs:222-223): use Down there (dead, out cold,
            // playing dead or carried, :338) and let the sim's survey decide (a living animal is never collected).
            bool dead = target.Body is { Dead: true } || (target.Body is null && target.Down);
            if (!dead || SanitationCrewMod.Context is not { } c) return;
#if MEITOU_MODERN
            if (Hooks.SelectionOf(__instance) is not { } owner || Hooks.SelectedIds?.Invoke(owner, null) is not IReadOnlyList<CharacterId> { Count: > 0 } selected) return;
#else
            if (Hooks.SelectedIds?.Invoke(__instance, null) is not IReadOnlyList<CharacterId> { Count: > 0 } selected) return;
#endif
            var caller = selected[0];
            __result.Add(("Call the crew", () => c.Enqueue(new CallCrewCommand(caller) { Tick = c.Tick + 1 })));
        }
        catch (Exception e) { SanitationCrewMod.LogError($"corpse verb: {e.Message}"); }
    }
}
