using System.Numerics;
using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class RaidVetoGearTests
{
    static readonly Vector2 Town = new(0, 0);
    static RaidView Raid(int phase, bool near = false, double since = -1) => new(Town, 2500, phase, near, since);

    [Theory]
    [InlineData(0, false, -1, false, true)]
    [InlineData(1, false, -1, false, true)]
    [InlineData(2, true, 5, false, true)]      // a raider still near
    [InlineData(2, false, 5, false, false)]    // over, no RC
    [InlineData(2, false, 5, true, false)]     // RC: 5 h ago, over
    [InlineData(2, false, 9.5, true, true)]    // RC: half an hour ago
    public void Raid_blocks(int phase, bool near, double since, bool rc, bool expected) =>
        Assert.Equal(expected, Rules.RaidBlocks(new Vector2(100, 0), [Raid(phase, near, since)], nowHours: 10, raidCommander: rc));

    [Fact]
    public void A_raid_on_a_far_town_does_not_block() =>
        Assert.False(Rules.RaidBlocks(new Vector2(2500 + 3001, 0), [Raid(0)], 10, false));

    [Fact]
    public void A_body_just_inside_town_radius_plus_300m_is_blocked() =>
        Assert.True(Rules.RaidBlocks(new Vector2(2500 + 3000, 0), [Raid(1)], 10, false));

    [Fact]
    public void Rc_phase_two_not_yet_seen_blocks() => Assert.True(Rules.RaidBlocks(new Vector2(0, 0), [Raid(2, since: -1)], 10, true));

    [Theory]
    [InlineData(Work.Carry, true, true, true, false, LiftChoice.Lift)]
    [InlineData(Work.Carry, false, true, true, false, LiftChoice.Pass)]   // this unit cannot carry (fighting, arm, crouching): an able one must ask the lift
    [InlineData(Work.Carry, false, false, true, false, LiftChoice.Bag)]   // nobody can carry, so nobody can ask: bag
    [InlineData(Work.Carry, true, true, false, false, LiftChoice.Bag)]    // the body cannot be lifted (race, held): always bagged
    [InlineData(Work.Bag, true, true, true, false, LiftChoice.Probe)]     // to be bagged but liftable: ask the lift first (another mod's veto)
    [InlineData(Work.Bag, true, false, true, false, LiftChoice.Probe)]
    [InlineData(Work.Bag, false, true, true, false, LiftChoice.Pass)]
    [InlineData(Work.Bag, true, true, true, true, LiftChoice.Lift)]       // refused once: the next able unit must try the lift
    [InlineData(Work.Bag, false, true, true, true, LiftChoice.Pass)]      // refused once, this unit cannot carry: leave it to another able one
    [InlineData(Work.Bag, false, false, true, true, LiftChoice.Skip)]     // refused once and no other unit can carry: never loop on it
    [InlineData(Work.Carry, true, true, false, true, LiftChoice.Bag)]     // refused once but no longer liftable: no veto to respect
    public void Lift_choice(Work work, bool unitCanCarry, bool otherCanCarry, bool bodyLiftable, bool refusedBefore, LiftChoice expected) =>
        Assert.Equal(expected, Rules.Choose(work, unitCanCarry, otherCanCarry, bodyLiftable, refusedBefore));

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, false, true)]     // carried by this unit
    [InlineData(true, false, false, false)]   // carried by someone else
    [InlineData(false, false, true, false)]   // in a bed or a cage
    [InlineData(true, true, true, false)]
    public void Still_ours(bool carried, bool carriedByUnit, bool inSomething, bool expected) =>
        Assert.Equal(expected, Rules.StillOurs(carried, carriedByUnit, inSomething));

    [Theory]
    [InlineData(-1, 7, VetoStep.Retry)]
    [InlineData(7, 7, VetoStep.Retry)]
    [InlineData(7, 9, VetoStep.Skip)]
    public void Veto(int previous, int unit, VetoStep expected) => Assert.Equal(expected, Rules.OnRefused(previous, unit));

    static GearRecord Gear(double hour, bool player = false, bool mod = false) => new("x", Vector3.Zero, hour, player, mod);

    [Theory]
    [InlineData(5.0, 5.0, 10, true)]                 // dropped at death
    [InlineData(5.0 - 10.0 / 60, 5.0, 10, true)]     // exactly 10 game minutes before
    [InlineData(5.0 - 11.0 / 60, 5.0, 10, false)]    // earlier: not this fight's
    [InlineData(6.0, 5.0, 10, true)]                 // after death
    [InlineData(5.0, 5.0, 30, true)]                 // 3 m
    [InlineData(5.0, 5.0, 30.5, false)]              // beyond 3 m
    public void Gear_by_time_and_distance(double dropped, double died, float distance, bool expected) =>
        Assert.Equal(expected, Rules.TakesGear(Gear(dropped), died, distance));

    [Fact] public void No_record_is_left() => Assert.False(Rules.TakesGear(null, 5, 0));
    [Fact] public void Player_drops_are_left() => Assert.False(Rules.TakesGear(Gear(5, player: true), 5, 0));
    [Fact] public void Our_own_drops_are_left() => Assert.False(Rules.TakesGear(Gear(5, mod: true), 5, 0));

    [Fact]
    public void Died_hour_from_ticks()
    {
        double perTick = (1.0 / 30) / Rules.SecondsPerGameHour;
        Assert.Equal(10 - 3000 * perTick, Rules.DiedHour(nowHours: 10, tick: 5000, diedTick: 2000, tickSeconds: 1.0 / 30), 9);
        Assert.Equal(10, Rules.DiedHour(10, 5000, -1, 1.0 / 30));   // unknown: now
    }

    [Fact]
    public void Hold_is_six_game_hours() => Assert.Equal((long)(6 * Rules.SecondsPerGameHour * 30), Rules.HoldTicks(1.0 / 30));
}
