using System.Reflection;
using Meitou.Simulation.Items;

namespace SanitationCrew.Game;

/// <summary>
/// <c>Inventory.Add</c> on every game. Meitou 0.20.0 changed it from <c>Add(ItemInstance)</c> to <c>Add(ItemInstance, bool mainShut = false)</c>
/// (Inventory.cs:147, for a live animal's closed main grid). The optional parameter is a new signature to .NET, so a call compiled against the
/// older game throws MissingMethodException on 0.20 the moment the calling method is compiled (before its own try/catch runs). The modern build
/// binds whichever the running game has, once; <c>mainShut</c> false is the old behaviour. The classic build (games up to 0.17.1) keeps the
/// direct call: those games never change.
/// </summary>
static class InventoryAdd
{
#if MEITOU_MODERN
    static Func<Inventory, ItemInstance, bool>? bound;

    internal static bool Add(Inventory inv, ItemInstance item) => (bound ??= Bind())(inv, item);

    /// <summary>The game's Add for this run, or one that adds nothing (and says so once) when neither form exists.</summary>
    static Func<Inventory, ItemInstance, bool> Bind()
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;
        var type = typeof(Inventory);
        if (type.GetMethod("Add", Flags, null, [typeof(ItemInstance)], null) is { } one && one.ReturnType == typeof(bool))
            return one.CreateDelegate<Func<Inventory, ItemInstance, bool>>();
        if (type.GetMethod("Add", Flags, null, [typeof(ItemInstance), typeof(bool)], null) is { } two && two.ReturnType == typeof(bool))
        {
            var add = two.CreateDelegate<Func<Inventory, ItemInstance, bool, bool>>();
            return (inv, item) => add(inv, item, false);
        }
        SanitationCrewMod.LogError("this game has no Inventory.Add(item) or Add(item, mainShut): items are not added to shops");
        return (_, _) => false;
    }

    /// <summary>Which form was bound (for the check program).</summary>
    internal static string Form()
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;
        var type = typeof(Inventory);
        if (type.GetMethod("Add", Flags, null, [typeof(ItemInstance)], null) is not null) return "Add(ItemInstance)";
        if (type.GetMethod("Add", Flags, null, [typeof(ItemInstance), typeof(bool)], null) is not null) return "Add(ItemInstance, bool)";
        return "none";
    }
#else
    internal static bool Add(Inventory inv, ItemInstance item) => inv.Add(item);

    internal static string Form() => "Add(ItemInstance)";
#endif
}
