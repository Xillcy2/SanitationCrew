using System.Runtime.CompilerServices;
using Meitou.Modding;
using SanitationCrew.Core;

namespace SanitationCrew;

/// <summary>The settings as the simulation reads them: one immutable copy, replaced whole when the player changes a setting (window thread);
/// the Director copies <see cref="Current"/> once a tick in its serial Inputs.</summary>
public sealed record Options
{
    internal static volatile Options Current = new();

    public Crew Crew { get; init; } = Crew.Robots;
    public bool CollectEnemies { get; init; } = true;
    public bool CollectOwn { get; init; } = true;
    public bool CollectAllies { get; init; } = true;
    public bool CollectAnimals { get; init; } = true;
    public GearMode Gear { get; init; } = GearMode.LeaveIt;
    public CostMode Cost { get; init; } = CostMode.OneUse;
    public int CooldownHours { get; init; } = 24;
    public int CatsPerBody { get; init; } = 25;
    public int RangeMetres { get; init; } = 200;
    public int BodiesPerUnit { get; init; } = 8;
    public int MaxUnits { get; init; } = 10;
    public bool AfterRaidNotice { get; init; } = true;
    public bool SpeechBubbles { get; init; } = true;
    public bool CollectLimbs { get; init; } = true;
    public bool ClearDroppedGear { get; init; } = true;
    public int JobBudgetSeconds { get; init; } = 300;

    /// <summary>Range in world units (10 per metre).</summary>
    public float Range => RangeMetres * 10f;

    public string Describe() =>
        $"crew {Crew switch { Crew.Undertakers => "undertakers", Crew.HiveDrones => "hive drones", _ => "robots" }}, collect "
        + $"[{(CollectEnemies ? "enemies " : "")}{(CollectOwn ? "own " : "")}{(CollectAllies ? "allies " : "")}{(CollectAnimals ? "animals" : "")}], "
        + $"gear {Gear}, cost {Cost}, range {RangeMetres} m, {BodiesPerUnit}/unit max {MaxUnits}, budget {JobBudgetSeconds} s, "
        + $"limbs {CollectLimbs}, dropped gear {ClearDroppedGear}, notice {AfterRaidNotice}, speech {SpeechBubbles}";
}

/// <summary>
/// Sanitation Crew's group on Settings &gt; Mod settings (<c>ModContext.AddSettings</c>). The property names are the saved keys: renaming one loses
/// the player's value. Lists are strings with <c>Options</c> so the page shows plain words (plan §1.1).
/// </summary>
public sealed class SettingsPage
{
    internal static readonly string[] CrewChoices = ["Robots", "Undertakers", "Hive drones"];
    internal static readonly string[] GearChoices = ["Leave it", "Drop where they lay"];
    internal static readonly string[] CostChoices = ["One use", "Reusable, cooldown", "Reusable, per body"];

    [Setting("Crew", Options = new[] { "Robots", "Undertakers", "Hive drones" }, Hint = "Who answers any of the three calling items.")]
    public string Crew { get; set; } = "Robots";

    [Setting("Collect enemies and strangers")] public bool CollectEnemies { get; set; } = true;
    [Setting("Collect your own fallen", Hint = "Their gear leaves with them unless 'Gear on bodies' drops it.")] public bool CollectOwn { get; set; } = true;
    [Setting("Collect allies' dead")] public bool CollectAllies { get; set; } = true;
    [Setting("Collect animals", Hint = "Meat, skins and teeth on a carcass go with it.")] public bool CollectAnimals { get; set; } = true;

    [Setting("Gear on bodies", Options = new[] { "Leave it", "Drop where they lay" }, Hint = "Leave it: gear goes with the body. Drop: it is left on the ground where the body lay.")]
    public string Gear { get; set; } = "Leave it";

    [Setting("Beacon cost", Options = new[] { "One use", "Reusable, cooldown", "Reusable, per body" }, Hint = "One use: the item is used up. Reusable: kept, with a cooldown or a price per body.")]
    public string Cost { get; set; } = "One use";

    [Setting("Cooldown (game hours)", Min = 1, Max = 72, Step = 1)] public int CooldownHours { get; set; } = 24;
    [Setting("Cats per body", Min = 0, Max = 500, Step = 5)] public int CatsPerBody { get; set; } = 25;
    [Setting("Range (m)", Min = 50, Max = 500, Step = 10, Hint = "Bodies this close to the caller are collected.")] public int RangeMetres { get; set; } = 200;
    [Setting("Bodies per unit", Min = 2, Max = 30, Step = 1)] public int BodiesPerUnit { get; set; } = 8;
    [Setting("Max units", Min = 2, Max = 20, Step = 1)] public int MaxUnits { get; set; } = 10;
    [Setting("After-raid notice", Hint = "Say how many bodies lie around your base when a raid on it ends.")] public bool AfterRaidNotice { get; set; } = true;
    [Setting("Speech bubbles")] public bool SpeechBubbles { get; set; } = true;
    [Setting("Collect severed limbs")] public bool CollectLimbs { get; set; } = true;
    [Setting("Clear dropped gear", Hint = "Loose items that fell around a body during the fight vanish with it. Items your people dropped stay.")]
    public bool ClearDroppedGear { get; set; } = true;
    [Setting("Job time budget (sim seconds)", Min = 60, Max = 1200, Step = 10, Hint = "Carrying stops when it would take longer than this; the rest are bagged.")]
    public int JobBudgetSeconds { get; set; } = 300;

    public Options ToOptions() => new()
    {
        Crew = Array.IndexOf(CrewChoices, Crew) switch { 1 => Core.Crew.Undertakers, 2 => Core.Crew.HiveDrones, _ => Core.Crew.Robots },
        CollectEnemies = CollectEnemies, CollectOwn = CollectOwn, CollectAllies = CollectAllies, CollectAnimals = CollectAnimals,
        Gear = Array.IndexOf(GearChoices, Gear) == 1 ? GearMode.DropWhereTheyLay : GearMode.LeaveIt,
        Cost = Array.IndexOf(CostChoices, Cost) switch { 1 => CostMode.ReusableCooldown, 2 => CostMode.ReusablePerBody, _ => CostMode.OneUse },
        CooldownHours = CooldownHours, CatsPerBody = CatsPerBody, RangeMetres = RangeMetres, BodiesPerUnit = BodiesPerUnit, MaxUnits = MaxUnits,
        AfterRaidNotice = AfterRaidNotice, SpeechBubbles = SpeechBubbles, CollectLimbs = CollectLimbs, ClearDroppedGear = ClearDroppedGear,
        JobBudgetSeconds = JobBudgetSeconds,
    };

    /// <summary>Registers the page (saved values are set before AddSettings returns) and keeps <see cref="Options.Current"/> in step. Null on a game without the page.</summary>
    public static Options? Register(ModContext c)
    {
        try { return RegisterNative(c); }
        catch (Exception e) when (e is MissingMethodException or TypeLoadException or MissingFieldException or ArgumentException or InvalidOperationException)
        {
            c.LogError($"settings page unavailable ({e.GetType().Name}: {e.Message}): using the defaults");
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Options RegisterNative(ModContext c)
    {
        var page = new SettingsPage();
        var group = c.AddSettings(page);
        group.Changed += _ =>
        {
            Options.Current = page.ToOptions();
            SanitationCrewMod.Log($"settings changed: {Options.Current.Describe()}");
        };
        return page.ToOptions();
    }
}
