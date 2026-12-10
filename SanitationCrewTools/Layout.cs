using Meitou.Data.Fcs;

namespace SanitationCrewTools;

/// <summary>
/// The record types the tools name. The modern game (0.17.2-nightly.20261109 on) renamed the members of <c>FcsRecordType</c> (its "naming pass":
/// SQUAD_TEMPLATE became SquadTemplate); the numbers are the same, so both builds compile to the same constants (MeitouMods/_dual/README.md).
/// </summary>
static class RecordTypes
{
#if MEITOU_MODERN
    internal const FcsRecordType Item = FcsRecordType.Item, Faction = FcsRecordType.Faction, Character = FcsRecordType.Character, Race = FcsRecordType.Race,
        Armour = FcsRecordType.Armour, SquadTemplate = FcsRecordType.SquadTemplate;
#else
    internal const FcsRecordType Item = FcsRecordType.ITEM, Faction = FcsRecordType.FACTION, Character = FcsRecordType.CHARACTER, Race = FcsRecordType.RACE,
        Armour = FcsRecordType.ARMOUR, SquadTemplate = FcsRecordType.SQUAD_TEMPLATE;
#endif
}
