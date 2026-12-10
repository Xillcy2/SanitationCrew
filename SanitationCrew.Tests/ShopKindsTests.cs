using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class ShopKindsTests
{
    [Theory]
    [InlineData(3, "", "Nomads", ItemKind.Bell)]
    [InlineData(0, "swamp bar", "Swampers", ItemKind.Bell)]
    [InlineData(0, "Bar (low food)", "x", ItemKind.Bell)]
    [InlineData(0, "Robotics limb vendor (best)", "x", ItemKind.Beacon)]
    [InlineData(0, "armor vendor ronin/tech hunter", "x", ItemKind.Beacon)]
    [InlineData(0, "Hi tech junk", "x", ItemKind.Beacon)]
    [InlineData(0, "hive", "x", ItemKind.Vial)]
    [InlineData(0, "trade goods", "Western Hive", ItemKind.Vial)]
    public void Kinds(int designation, string vendor, string faction, ItemKind expected) =>
        Assert.Contains(expected, ShopKinds.Of(designation, vendor.Length > 0 ? [vendor] : [], faction));

    [Theory]
    [InlineData("barracks holy")]      // "bar" only as a whole word
    [InlineData("crossbows swamp")]
    [InlineData("weapon vendor UC")]
    [InlineData("robot house")]        // the loot of a robot house (skin and skeleton bandit camps), not a robot shop
    public void Not_stocked(string vendor) => Assert.Empty(ShopKinds.Of(0, [vendor], "United Cities"));

    [Fact]
    public void A_hive_bar_gets_both() => Assert.Equal([ItemKind.Bell, ItemKind.Vial], ShopKinds.Of(3, [], "Western Hive"));
}
