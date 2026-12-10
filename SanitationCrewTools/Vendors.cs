using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using SanitationCrew.Core;

namespace SanitationCrewTools;

/// <summary>Which shop templates of the owner's load order would stock each item (ShopKinds, approximated with the template's own faction). Only trader
/// templates with vendor lists count: the engine makes and refills a shop for no other squad.</summary>
static class Vendors
{
    public static int Run()
    {
        var g = GameData.Load();
        var hits = new Dictionary<ItemKind, List<string>> { [ItemKind.Beacon] = [], [ItemKind.Bell] = [], [ItemKind.Vial] = [] };
        foreach (var rec in g.Db.OfType(RecordTypes.SquadTemplate))
        {
            var t = SquadTemplate.From(rec);
            if (!t.HasShop) continue;   // only these get a shop and so a TradeSystem.Refill (TradeSystem.TemplateOf, TradeSystem.cs:327)
            var names = t.Vendors.Select(v => g.Db.Find(v.Id)?.Name ?? v.Id).ToList();
            string faction = rec.GetReferences("faction").Select(x => g.Db.Find(x.TargetStringId)?.Name).FirstOrDefault() ?? "";
            foreach (var k in ShopKinds.Of(t.BuildingDesignation, names, faction)) hits[k].Add($"{t.Name} [{faction}] ({string.Join(", ", names)})");
        }
        foreach (var (k, list) in hits)
        {
            Console.WriteLine($"== {k}: {list.Count} shop templates");
            foreach (var line in list.Take(40)) Console.WriteLine("   " + line);
        }
        return hits.Values.All(l => l.Count > 0) ? 0 : 1;
    }
}
