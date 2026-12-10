using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class EligibilityTests
{
    const long MinAge = 110;   // 2 game minutes at 1/30 s ticks = 2/60 * 1200/11 * 30 = 109.09 -> 110
    static readonly Options All = new();

    static BodyFacts Body(bool dead = true, long age = 1000, bool carried = false, bool held = false, bool bounty = false, bool unique = false,
        BodyKind kind = BodyKind.Stranger, bool raid = false, bool crew = false) => new(dead, age, carried, held, bounty, unique, kind, raid, crew);

    [Fact] public void A_plain_old_stranger_corpse_is_collected() => Assert.Equal(Skip.None, Rules.Eligible(Body(), All, MinAge));
    [Fact] public void Alive_is_never_collected() => Assert.Equal(Skip.Alive, Rules.Eligible(Body(dead: false), All, MinAge));
    [Fact] public void Younger_than_two_game_minutes_waits() => Assert.Equal(Skip.TooFresh, Rules.Eligible(Body(age: MinAge - 1), All, MinAge));
    [Fact] public void Unknown_age_waits() => Assert.Equal(Skip.TooFresh, Rules.Eligible(Body(age: -1), All, MinAge));
    [Fact] public void Exactly_two_minutes_is_old_enough() => Assert.Equal(Skip.None, Rules.Eligible(Body(age: MinAge), All, MinAge));
    [Fact] public void Carried_is_held() => Assert.Equal(Skip.Held, Rules.Eligible(Body(carried: true), All, MinAge));
    [Fact] public void Caged_or_in_bed_is_held() => Assert.Equal(Skip.Held, Rules.Eligible(Body(held: true), All, MinAge));
    [Fact] public void Unclaimed_bounty_is_left() => Assert.Equal(Skip.Bounty, Rules.Eligible(Body(bounty: true), All, MinAge));
    [Fact] public void Uniques_are_left() => Assert.Equal(Skip.Unique, Rules.Eligible(Body(unique: true), All, MinAge));
    [Fact] public void A_raid_still_on_blocks() => Assert.Equal(Skip.RaidOn, Rules.Eligible(Body(raid: true), All, MinAge));
    [Fact] public void A_crew_unit_is_never_a_body() => Assert.Equal(Skip.Crew, Rules.Eligible(Body(crew: true), All, MinAge));

    [Theory]
    [InlineData(BodyKind.Stranger)] [InlineData(BodyKind.Own)] [InlineData(BodyKind.Ally)] [InlineData(BodyKind.Animal)]
    public void Each_kind_has_its_own_toggle(BodyKind kind)
    {
        var off = kind switch
        {
            BodyKind.Own => All with { CollectOwn = false },
            BodyKind.Ally => All with { CollectAllies = false },
            BodyKind.Animal => All with { CollectAnimals = false },
            _ => All with { CollectEnemies = false },
        };
        Assert.Equal(Skip.KindOff, Rules.Eligible(Body(kind: kind), off, MinAge));
        Assert.Equal(Skip.None, Rules.Eligible(Body(kind: kind), All, MinAge));
    }

    [Fact]
    public void Min_age_is_two_game_minutes_in_ticks() => Assert.Equal(MinAge, Rules.MinAgeTicks(1.0 / 30));

    [Fact]
    public void Our_game_hour_matches_the_engine() => Assert.Equal(Meitou.Simulation.World.SecondsPerGameHour, Rules.SecondsPerGameHour);
}
