using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class OptionsTests
{
    [Fact] public void Page_defaults_are_the_option_defaults() => Assert.Equal(new Options(), new SettingsPage().ToOptions());

    [Fact]
    public void Defaults_are_the_spec_table()
    {
        var o = new Options();
        Assert.Equal((Crew.Robots, true, true, true, true, GearMode.LeaveIt, CostMode.OneUse), (o.Crew, o.CollectEnemies, o.CollectOwn, o.CollectAllies, o.CollectAnimals, o.Gear, o.Cost));
        Assert.Equal((24, 25, 200, 8, 10, 300), (o.CooldownHours, o.CatsPerBody, o.RangeMetres, o.BodiesPerUnit, o.MaxUnits, o.JobBudgetSeconds));
        Assert.True(o.AfterRaidNotice && o.SpeechBubbles && o.CollectLimbs && o.ClearDroppedGear);
    }

    [Theory]
    [InlineData("Robots", Crew.Robots)] [InlineData("Undertakers", Crew.Undertakers)] [InlineData("Hive drones", Crew.HiveDrones)] [InlineData("?", Crew.Robots)]
    public void Crew_from_the_list(string label, Crew expected) => Assert.Equal(expected, new SettingsPage { Crew = label }.ToOptions().Crew);

    [Theory]
    [InlineData("One use", CostMode.OneUse)] [InlineData("Reusable, cooldown", CostMode.ReusableCooldown)] [InlineData("Reusable, per body", CostMode.ReusablePerBody)]
    public void Cost_from_the_list(string label, CostMode expected) => Assert.Equal(expected, new SettingsPage { Cost = label }.ToOptions().Cost);

    [Fact] public void Gear_from_the_list() => Assert.Equal(GearMode.DropWhereTheyLay, new SettingsPage { Gear = "Drop where they lay" }.ToOptions().Gear);

    [Fact]
    public void Saved_keys_are_the_property_names_in_order()
    {
        var names = typeof(SettingsPage).GetProperties().Where(p => p.GetCustomAttributes(typeof(Meitou.Modding.SettingAttribute), false).Length > 0)
            .OrderBy(p => p.MetadataToken).Select(p => p.Name);
        Assert.Equal(["Crew", "CollectEnemies", "CollectOwn", "CollectAllies", "CollectAnimals", "Gear", "Cost", "CooldownHours", "CatsPerBody",
            "RangeMetres", "BodiesPerUnit", "MaxUnits", "AfterRaidNotice", "SpeechBubbles", "CollectLimbs", "ClearDroppedGear", "JobBudgetSeconds"], names);
    }

    [Fact]
    public void Ranges_are_the_spec_table()
    {
        static (double, double) R(string n) => typeof(SettingsPage).GetProperty(n)!.GetCustomAttributes(typeof(Meitou.Modding.SettingAttribute), false)
            .Cast<Meitou.Modding.SettingAttribute>().Select(a => (a.Min, a.Max)).Single();
        Assert.Equal((1, 72), R("CooldownHours")); Assert.Equal((0, 500), R("CatsPerBody")); Assert.Equal((50, 500), R("RangeMetres"));
        Assert.Equal((2, 30), R("BodiesPerUnit")); Assert.Equal((2, 20), R("MaxUnits")); Assert.Equal((60, 1200), R("JobBudgetSeconds"));
    }

    [Fact]
    public void Every_list_default_is_one_of_its_options()
    {
        foreach (var p in typeof(SettingsPage).GetProperties())
            if (p.GetCustomAttributes(typeof(Meitou.Modding.SettingAttribute), false) is [Meitou.Modding.SettingAttribute { Options.Length: > 0 } a])
                Assert.Contains((string)p.GetValue(new SettingsPage())!, a.Options);
    }

    [Fact] public void Describe_names_the_crew() => Assert.Contains("robots", new Options().Describe());
}
