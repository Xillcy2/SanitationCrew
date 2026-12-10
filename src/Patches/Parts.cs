using System.Reflection;
using HarmonyLib;
using Meitou.Modding;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>Installs each part on its own (GQ Ui/Parts.cs pattern): a part whose members are missing, or whose patch throws, logs one line and stays off.</summary>
static class Parts
{
    internal sealed record Part(string Name, (string Name, MethodInfo? Member)[] Needs, Action<Harmony> Install, bool Required);

    internal static readonly List<string> On = [], Off = [];
    internal static bool Has(string part) => On.Contains(part);
    internal static string Summary => $"on [{string.Join(", ", On)}]" + (Off.Count > 0 ? $", off [{string.Join(", ", Off)}]" : "");

    /// <summary>Every part (shared with SanitationCrewCheck).</summary>
    internal static List<Part> Table() =>
    [
        new("guard", Hooks.Guard, Guard.Install, Required: true),
        new("stock", [("TradeSystem.Refill", Hooks.Refill)], Stock.Install, Required: false),
#if !MEITOU_CURRENT   // the Current build (0.21.0 on) takes both through the engine's mod hooks instead (EngineHooks)
        new("item use", [("QuickMove (PlayerSystem, or QuickMoves from 0.17.3)", Hooks.QuickMove)], PlayerSide.InstallItemUse, Required: false),
        new("corpse verb", [("Verbs(CharacterSnapshot)", Hooks.Verbs), ("SelectedIds()", Hooks.SelectedIds)], PlayerSide.InstallVerb, Required: false),
#endif
        new("dropped gear", [("GroundItems.Drop", Hooks.Drop)], GearPatch.Install, Required: false),
    ];

    /// <summary>Installs every part; false when a required one failed (the mod must then stay off).</summary>
    internal static bool InstallAll(Harmony h, Action<string> log)
    {
        On.Clear(); Off.Clear();
        foreach (var part in Table())
        {
            var missing = Hooks.Missing(part.Needs);
            if (missing.Count > 0) { log($"{part.Name} off ({string.Join(", ", missing)} not found)"); Off.Add(part.Name); if (part.Required) return false; continue; }
            try { part.Install(h); On.Add(part.Name); }
            catch (Exception e) { log($"{part.Name} off ({e.GetBaseException().Message})"); Off.Add(part.Name); if (part.Required) return false; }
        }
        return true;
    }
}
