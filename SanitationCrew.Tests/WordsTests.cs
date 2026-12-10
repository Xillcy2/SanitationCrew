using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class WordsTests
{
    [Fact]
    public void Call_message_as_the_spec_example() =>
        Assert.Equal("The beacon chirps. 47 remains within range. A sanitation crew is on its way.", Words.Call(ItemKind.Beacon, Crew.Robots, 47, false));

    [Fact]
    public void One_body_is_singular() => Assert.Contains(" 1 body within range.", Words.Call(ItemKind.Bell, Crew.Undertakers, 1, false));

    [Fact]
    public void Cap_warning_is_added() => Assert.Contains("oldest dropped items", Words.Call(ItemKind.Vial, Crew.HiveDrones, 3, true));

    [Fact] public void Nothing_here() => Assert.Equal("Nothing to collect here.", Words.Nothing);
    [Fact] public void Need_item() => Assert.Equal("You need a beacon to call the crew.", Words.NeedItem);
    [Fact] public void Done() => Assert.Equal("Area sanitised. 47 remains collected.", Words.Done(Crew.Robots, 47));
    [Fact] public void Raid_over() => Assert.Equal("The raid is over. 31 bodies lie around your base. A beacon can call a crew.", Words.RaidOver(31));
    [Fact] public void Raid_over_singular() => Assert.StartsWith("The raid is over. 1 body lies", Words.RaidOver(1));
    [Fact] public void No_crew() => Assert.Equal("The crew could not come. Nothing was charged.", Words.NoCrew);
    [Fact] public void Away() => Assert.Equal("The crew finished while you were away.", Words.Away);
    [Fact] public void Cooldown_rounds_up() => Assert.Equal("The crew can be called again in 3 hours.", Words.Cooldown(2.2));
    [Fact] public void Money() => Assert.Equal("The crew asks 1175 cats for 47 bodies. You have 300.", Words.NoMoney(1175, 47, 300));

    [Theory] [InlineData(Crew.Robots, "Sanitation Unit")] [InlineData(Crew.Undertakers, "Undertaker")] [InlineData(Crew.HiveDrones, "Corpse Drone")]
    public void Unit_names(Crew crew, string name) => Assert.Equal(name, Words.UnitName(crew));

    [Fact]
    public void Every_crew_has_barks() { foreach (Crew c in Enum.GetValues<Crew>()) Assert.True(Words.Barks(c).Length >= 3); }

    [Fact]
    public void Everything_is_ascii()
    {
        var all = new List<string> { Words.Nothing, Words.NeedItem, Words.Away, Words.Busy, Words.NoCrew, Words.RaidOver(2) };
        foreach (Crew c in Enum.GetValues<Crew>()) { all.AddRange(Words.Barks(c)); all.Add(Words.Done(c, 2)); all.Add(Words.UnitName(c)); }
        foreach (ItemKind k in Enum.GetValues<ItemKind>()) { all.Add(Words.Call(k, Crew.Robots, 2, true)); all.Add(Words.ItemName(k)); all.Add(Words.ItemDescription(k)); }
        Assert.All(all, s => Assert.True(s.All(ch => ch < 128), s));
    }
}
