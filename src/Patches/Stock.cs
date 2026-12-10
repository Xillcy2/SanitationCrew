using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Trading;
using SanitationCrew.Core;
using SanitationCrew.Game;

namespace SanitationCrew.Patches;

/// <summary>Postfix on private TradeSystem.Refill (TradeSystem.cs:511; GQ RankShop.cs): 1-2 of the matching item after every restock (ShopFiller.Fill clears stock first, Shop.cs:196).</summary>
static class Stock
{
    internal static void Install(Harmony h) => h.Patch(Hooks.Refill, postfix: new HarmonyMethod(typeof(Stock), nameof(AfterRefill)));

    static void AfterRefill(World world, Squad squad, Shop shop, SquadTemplate template)
    {
        try
        {
            if (SanitationCrewMod.Context?.Population is not { } data) return;
            var names = template.Vendors.Select(v => data.Db.Find(v.Id)?.Name ?? "").ToList();
            string faction = squad.Faction >= 0 && squad.Faction < data.Relations.Count ? data.Relations.Factions[squad.Faction].Name : "";
            foreach (var kind in ShopKinds.Of(template.BuildingDesignation, names, faction))
            {
                string id = Ids.Items[(int)kind];
                int want = 1 + ((squad.Id + shop.Fills) & 1);
                int have = shop.Stock.All().Where(i => i.Record == id).Sum(i => i.Quantity);
                if (have >= want || data.Items.Create(id, want - have) is not { } item) continue;
                if (!InventoryAdd.Add(shop.Stock, item)) SanitationCrewMod.Log($"no room for {Words.ItemName(kind)} in {template.Name}");
            }
        }
        catch (Exception e) { SanitationCrewMod.LogError($"stock: {e.Message}"); }
    }
}
