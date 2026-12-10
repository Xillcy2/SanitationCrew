using SanitationCrew.Core;

namespace SanitationCrew;

/// <summary>Every line the player reads (world.Post, world.Bark, item names/descriptions in the generator). ASCII only.</summary>
public static class Words
{
    public const string Nothing = "Nothing to collect here.";
    public const string NeedItem = "You need a beacon to call the crew.";
    public const string Away = "The crew finished while you were away.";
    public const string Busy = "A crew is already at work.";
    /// <summary>The spawn failed: the call was refunded.</summary>
    public const string NoCrew = "The crew could not come. Nothing was charged.";

    static string Bodies(int n) => n == 1 ? "1 body" : $"{n} bodies";

    public static string ItemName(ItemKind k) => k switch { ItemKind.Bell => "Undertaker's Bell", ItemKind.Vial => "Pheromone Vial", _ => "Sanitation Beacon" };

    public static string ItemDescription(ItemKind k) => (k switch
    {
        ItemKind.Bell => "A heavy iron bell. Its toll carries far, and those who tend the dead answer it.",
        ItemKind.Vial => "A sealed vial of hive pheromone. Drones that clear the dead follow the scent.",
        _ => "An old-world signal beacon. Somewhere, cleanup machines still listen for it.",
    }) + " Right-click it in an inventory to call a crew for the dead nearby.";

    static string Sound(ItemKind k) => k switch { ItemKind.Bell => "The bell tolls.", ItemKind.Vial => "The vial hisses open.", _ => "The beacon chirps." };

    static string Coming(Crew c) => c switch
    {
        Crew.Undertakers => "The undertakers are on their way.",
        Crew.HiveDrones => "A drone crew is on its way.",
        _ => "A sanitation crew is on its way.",
    };

    /// <summary>The call message (spec §3 example). Robots count "remains", the others "bodies".</summary>
    public static string Call(ItemKind used, Crew crew, int n, bool capWarning)
    {
        string count = crew == Crew.Robots ? $"{n} remains" : Bodies(n);
        string s = $"{Sound(used)} {count} within range. {Coming(crew)}";
        return capWarning ? s + " Their gear will push the oldest dropped items off the ground." : s;
    }

    public static string Done(Crew crew, int n) => crew switch
    {
        Crew.Undertakers => $"The undertakers are done. {Bodies(n)} taken to rest.",
        Crew.HiveDrones => $"The drones are done. {Bodies(n)} cleared.",
        _ => $"Area sanitised. {n} remains collected.",
    };

    public static string RaidOver(int n) => $"The raid is over. {Bodies(n)} {(n == 1 ? "lies" : "lie")} around your base. A beacon can call a crew.";

    public static string Cooldown(double hoursLeft) { int h = Math.Max(1, (int)Math.Ceiling(hoursLeft)); return $"The crew can be called again in {h} hour{(h == 1 ? "" : "s")}."; }

    public static string NoMoney(long cost, int bodies, long money) => $"The crew asks {cost} cats for {Bodies(bodies)}. You have {money}.";

    public static string UnitName(Crew c) => c switch { Crew.Undertakers => "Undertaker", Crew.HiveDrones => "Corpse Drone", _ => "Sanitation Unit" };

    public static string[] Barks(Crew c) => c switch
    {
        Crew.Undertakers => ["Rest now.", "We take care of the dead.", "Another one for the earth.", "Peace, friend."],
        Crew.HiveDrones => ["For the hive.", "The dead are taken.", "Clean. Clean.", "Prince wills it."],
        _ => ["Remains logged.", "Sanitation in progress. Please stand clear.", "Biological waste detected.", "Removing hazard."],
    };
}
