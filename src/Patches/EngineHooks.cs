#if MEITOU_CURRENT
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>
/// The player's two ways to call (spec §5.1) through the engine's own mod hooks, in the Current build (Meitou 0.21.0 on): a right click on one of the
/// three crew items is an item use (<c>ModContext.AddItemUse</c>, docs/modding.md "Item use"), and "Call the crew" is a row of the character's
/// right-click menu (<c>UiRegistration.AddCharacterMenuVerbs</c>, "Right-click menu rows"). Up to 0.20 the same two are Harmony patches on the game's
/// QuickMove and Verbs (<see cref="PlayerSide"/>), whose names and classes moved twice; the engine hooks are the game's stable API, so this build
/// patches neither.
/// </summary>
static class EngineHooks
{
    /// <summary>The parts' names in the "ready" line.</summary>
    internal const string ItemUsePart = "item use (engine hook)", MenuRowPart = "corpse row (engine hook)";

    internal static void Register(ModContext c)
    {
        try
        {
            foreach (string record in Ids.Items) c.AddItemUse(record, Use);
            Parts.On.Add(ItemUsePart);
        }
        catch (Exception e)
        {
            c.LogError($"item use off ({e.GetBaseException().Message})");
            Parts.Off.Add(ItemUsePart);
        }

        try
        {
            c.AddUi(new MenuRows());
            Parts.On.Add(MenuRowPart);
        }
        catch (Exception e)
        {
            c.LogError($"corpse row off ({e.GetBaseException().Message})");
            Parts.Off.Add(MenuRowPart);
        }
    }

    /// <summary>
    /// A right click on a crew item in a player character's own window (the engine has already checked: the player's character, its own inventory,
    /// an item a quick move could act on and not locked on). Serial, in the player system's step. True: the click is ours, whatever Call did (it may
    /// have taken the item or the money before a throw), so the game does not also equip or move the item.
    /// </summary>
    internal static bool Use(ItemUse use)
    {
        if (Director.Current is not { } d) return false;
        try { d.Call(use.World, use.User, use.Item, use.Inventory); }
        catch (Exception e) { SanitationCrewMod.LogError($"item use: call failed: {e}"); }
        return true;
    }

    /// <summary>
    /// "Call the crew" on a dead person or a down animal, for the first selected character; the sim does every check (the same rule as the patched
    /// menu's <c>PlayerSide.AfterVerbs</c>). Runs on the host thread whenever the game asks for the menu (every frame a character is under the
    /// pointer): it reads only the context and allocates only when it offers the row.
    /// </summary>
    internal static IEnumerable<UiMenuVerb> Rows(UiMenuContext context)
    {
        var target = context.Target;
        // A person's snapshot carries BodyStatus.Dead; an animal's Body is null (WorldSnapshot): use Down there and let the sim's survey decide
        // (a living animal is never collected).
        bool dead = target.Body is { Dead: true } || (target.Body is null && target.Down);
        if (!dead || context.Selected.Count == 0) return [];
        var caller = context.Selected[0];
        return [new UiMenuVerb("Call the crew", () => context.Enqueue(new CallCrewCommand(caller) { Tick = context.Tick + 1 }))];
    }

    sealed class MenuRows : IUiExtension
    {
        public string Id => "SanitationCrew.menu";
        public void Register(UiRegistration registration) => registration.AddCharacterMenuVerbs(Rows);
    }
}
#endif
