using System.Numerics;
using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class SplitTests
{
    [Theory]
    [InlineData(1, 8, 10, 2)]    // never fewer than 2
    [InlineData(16, 8, 10, 2)]
    [InlineData(17, 8, 10, 3)]
    [InlineData(47, 8, 10, 6)]
    [InlineData(500, 8, 10, 10)] // capped
    [InlineData(5, 2, 20, 3)]
    public void Unit_count(int bodies, int perUnit, int max, int expected) => Assert.Equal(expected, Rules.Units(bodies, perUnit, max));

    [Fact]
    public void Carry_cost_is_walk_lift_and_round_trip()
    {
        var (work, cost) = Rules.Decide(finish: 0, toBody: 550, bodyToExit: 1100, onScreen: true, carriable: true, budget: 300);
        Assert.Equal(Work.Carry, work);
        Assert.Equal(10 + 1.5 + 40, cost, 3);    // 550/55 + 1.5 + 2*1100/55
    }

    [Fact]
    public void Off_screen_bodies_are_bagged()
    {
        var (work, cost) = Rules.Decide(0, 550, 1100, onScreen: false, carriable: true, budget: 300);
        Assert.Equal(Work.Bag, work);
        Assert.Equal(10 + 4, cost, 3);
    }

    [Fact]
    public void A_race_that_cannot_be_carried_is_bagged() => Assert.Equal(Work.Bag, Rules.Decide(0, 550, 1100, true, carriable: false, 300).Work);

    [Fact]
    public void Carrying_past_the_budget_bags_instead()
    {
        Assert.Equal(Work.Carry, Rules.Decide(finish: 248.5, 550, 1100, true, true, budget: 300).Work);   // 248.5 + 51.5 = 300
        Assert.Equal(Work.Bag, Rules.Decide(finish: 248.6, 550, 1100, true, true, budget: 300).Work);
    }

    [Fact]
    public void Bagging_proceeds_even_past_the_budget() => Assert.Equal(Work.Bag, Rules.Decide(10_000, 550, 1100, false, true, 300).Work);

    [Fact]
    public void Nearest_skips_taken_bodies()
    {
        Vector2[] bodies = [new(100, 0), new(10, 0), new(50, 0)];
        Assert.Equal(1, Rules.Nearest(Vector2.Zero, bodies, new HashSet<int>()));
        Assert.Equal(2, Rules.Nearest(Vector2.Zero, bodies, new HashSet<int> { 1 }));
        Assert.Equal(-1, Rules.Nearest(Vector2.Zero, bodies, new HashSet<int> { 0, 1, 2 }));
    }

    [Fact]
    public void Nearest_breaks_ties_by_index() => Assert.Equal(0, Rules.Nearest(Vector2.Zero, [new(10, 0), new(-10, 0)], new HashSet<int>()));

    [Theory]
    [InlineData(CostMode.OneUse, 0, 0, 0, 0, null)]
    [InlineData(CostMode.ReusableCooldown, 10, 12, 0, 0, "cooldown")]
    [InlineData(CostMode.ReusableCooldown, 12, 12, 0, 0, null)]
    [InlineData(CostMode.ReusablePerBody, 0, 0, 999, 1000, "money")]
    [InlineData(CostMode.ReusablePerBody, 0, 0, 1000, 1000, null)]
    public void Cost_refusal(CostMode mode, double now, double cooldownEnd, long money, long cost, string? expected) =>
        Assert.Equal(expected, Rules.CostRefusal(mode, now, cooldownEnd, money, cost));

    [Fact]
    public void Per_body_cost() => Assert.Equal(47 * 25, Rules.Cost(47, 25));

    [Fact]
    public void Each_limb_goes_to_the_nearest_body()
    {
        var bodies = new List<Vector2> { new(0, 0), new(100, 0), new(0, 100) };
        var limbs = new List<Vector2> { new(90, 5), new(-40, -40), new(10, 80), new(50, 0) };
        Assert.Equal([1, 0, 2, 0], Rules.LimbOwners(limbs, bodies));   // a tie goes to the lower index
    }

    [Fact]
    public void Limbs_with_no_bodies_have_no_owner() => Assert.Equal([-1], Rules.LimbOwners([new(1, 1)], []));
}
