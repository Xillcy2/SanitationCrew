using System.Numerics;

namespace SanitationCrew.Core;

/// <summary>The crew the settings choose (spec §4 "Crew").</summary>
public enum Crew { Robots, Undertakers, HiveDrones }

/// <summary>Which of the three items was used (shops and the first words of the call message).</summary>
public enum ItemKind { Beacon, Bell, Vial }

public enum GearMode { LeaveIt, DropWhereTheyLay }

public enum CostMode { OneUse, ReusableCooldown, ReusablePerBody }

/// <summary>Whose body it is, for the four "Collect …" toggles. Own wins over animal (a player's dog is "your own fallen").</summary>
public enum BodyKind { Stranger, Own, Ally, Animal }

/// <summary>Why a body is not collected (None: it is).</summary>
public enum Skip { None, Alive, TooFresh, RaidOn, Bounty, Unique, Held, KindOff, Crew }

/// <summary>What a unit does with a body.</summary>
public enum Work { Carry, Bag }

/// <summary>Everything the eligibility rule needs to know about one corpse (read by Survey from the character table).</summary>
public readonly record struct BodyFacts(
    bool Dead, long AgeTicks, bool Carried, bool InSomething, bool UnclaimedBounty, bool Unique, BodyKind Kind, bool RaidBlocks, bool IsCrew);

/// <summary>One raid near a town, as RaidWatch sees it. <see cref="PhaseTwoSince"/> is the game hour this mod first saw Phase 2 (-1: not yet).</summary>
public readonly record struct RaidView(Vector2 Town, float Radius, int Phase, bool RaiderNear, double PhaseTwoSince);

/// <summary>When and by whom a ground item was dropped (the mod's own record; the engine keeps none).</summary>
public readonly record struct GearRecord(string Record, Vector3 At, double Hour, bool Player, bool Mod);

/// <summary>The step after a refused lift (spec §5.3; plan §1 decision 2).</summary>
public enum VetoStep { Retry, Skip }

/// <summary>
/// What one unit does with the body it was given: lift it, bag it, ask the lift once and then bag it (<see cref="Probe"/>: honours another mod's
/// veto), leave it for another unit, or skip it for good.
/// </summary>
public enum LiftChoice { Lift, Bag, Pass, Probe, Skip }

/// <summary>A raid instance: its faction and its id within the faction (CampaignInstance.Id, saved by the game).</summary>
public readonly record struct RaidKey(int Faction, int Id);

/// <summary>The game hour this mod first saw a raid in Phase 2.</summary>
public readonly record struct RaidSince(RaidKey Raid, double Hour);
