using System.Text.RegularExpressions;

namespace SanitationCrew.Core;

/// <summary>Which of the crew items a shop keeps in stock (spec §5 "Stock"), from what <c>TradeSystem.Refill</c> knows about it.</summary>
public static partial class ShopKinds
{
    [GeneratedRegex(@"\bbar\b", RegexOptions.IgnoreCase)] private static partial Regex BarWord();
    [GeneratedRegex(@"robot(?! house)|tech hunter|hi tech|engineering research|ancient lab", RegexOptions.IgnoreCase)] private static partial Regex TechWords();
    [GeneratedRegex(@"\bhive\b", RegexOptions.IgnoreCase)] private static partial Regex HiveWord();

    /// <summary>The items, in <see cref="ItemKind"/> order. Designation 3 = BAR (<c>ShopFiller.VendorLinks</c>).</summary>
    public static List<ItemKind> Of(int buildingDesignation, IReadOnlyList<string> vendorNames, string factionName)
    {
        var kinds = new List<ItemKind>();
        if (vendorNames.Any(n => TechWords().IsMatch(n))) kinds.Add(ItemKind.Beacon);
        if (buildingDesignation == 3 || vendorNames.Any(n => BarWord().IsMatch(n))) kinds.Add(ItemKind.Bell);
        if (HiveWord().IsMatch(factionName) || vendorNames.Any(n => HiveWord().IsMatch(n))) kinds.Add(ItemKind.Vial);
        return kinds;
    }
}
