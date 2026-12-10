namespace SanitationCrew;

/// <summary>
/// The string ids of the records SanitationCrew.mod defines (written by SanitationCrewTools, read by the mod). Numbers are fixed forever: a
/// renumbered record is a different record in every save. Add new ones, never change one.
/// </summary>
public static class Ids
{
    public const string File = "SanitationCrew.mod";
    static string Of(int n) => $"{n}-{File}";

    public static readonly string Faction = Of(101);
    public static readonly string RaceRobot = Of(201), RaceDrone = Of(202);
    public static readonly string CharRobot = Of(301), CharUndertaker = Of(302), CharDrone = Of(303);
    public static readonly string ItemBeacon = Of(401), ItemBell = Of(402), ItemVial = Of(403);

    /// <summary>The three items, in <see cref="Core.ItemKind"/> order.</summary>
    public static readonly string[] Items = [ItemBeacon, ItemBell, ItemVial];

    /// <summary>The character record of each crew, in <see cref="Core.Crew"/> order.</summary>
    public static readonly string[] Characters = [CharRobot, CharUndertaker, CharDrone];

    /// <summary>The body file of each crew (in the mod's bodies folder), in <see cref="Core.Crew"/> order.</summary>
    public static readonly string[] BodyFiles = ["sanitation_unit.bod2", "undertaker.bod2", "corpse_drone.bod2"];

    /// <summary>Which of our items a record id is (-1: none).</summary>
    public static int ItemIndex(string? record) => record is null ? -1 : Array.IndexOf(Items, record);
}
