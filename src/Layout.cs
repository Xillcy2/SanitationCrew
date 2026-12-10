// The namespaces that differ between the two game layouts (MeitouMods/_dual/README.md). From 0.17.2-nightly.20261109 ("Modern") the game keeps
// these Meitou.Simulation types in sub-namespaces: PopulationSystem, PopulationData, CampaignInstance, CampaignTown (Population); Squad,
// UniqueCharacters (Factions); BodySystem, MedicalClock (Bodies); TaskStart, TaskSource, StartResult (Ai); CharacterTask, SpeedMode,
// AnimationSystem, MovementSystem, PathService (Movement); PlayerSystem (Player). The classic build (games up to 0.17.1) finds them all in
// Meitou.Simulation and needs none of these.
#if MEITOU_MODERN
global using Meitou.Simulation.Population;
global using Meitou.Simulation.Factions;
global using Meitou.Simulation.Bodies;
global using Meitou.Simulation.Ai;
global using Meitou.Simulation.Movement;
global using Meitou.Simulation.Player;
#endif

namespace SanitationCrew
{
    /// <summary>
    /// The AI task rows the mod names (also SanitationCrewCheck). The modern game renamed the members of <c>TaskType</c> (its "naming pass":
    /// TRAVEL_TO_TARGET_PACKAGE became TravelToTargetPackage); the numbers are the same, so both builds compile to the same constants.
    /// </summary>
    static class Tasks
    {
#if MEITOU_MODERN
        internal const Meitou.Data.Gameplay.Ai.TaskType TakeIntruderOutsideTown = Meitou.Data.Gameplay.Ai.TaskType.TakeIntruderOutsideTown;
        internal const Meitou.Data.Gameplay.Ai.TaskType TravelToTargetPackage = Meitou.Data.Gameplay.Ai.TaskType.TravelToTargetPackage;
        internal const Meitou.Data.Gameplay.Ai.TaskType LiftPersonPlayerOrder = Meitou.Data.Gameplay.Ai.TaskType.LiftPersonPlayerOrder;
#else
        internal const Meitou.Data.Gameplay.Ai.TaskType TakeIntruderOutsideTown = Meitou.Data.Gameplay.Ai.TaskType.TAKE_INTRUDER_OUTSIDE_TOWN;
        internal const Meitou.Data.Gameplay.Ai.TaskType TravelToTargetPackage = Meitou.Data.Gameplay.Ai.TaskType.TRAVEL_TO_TARGET_PACKAGE;
        internal const Meitou.Data.Gameplay.Ai.TaskType LiftPersonPlayerOrder = Meitou.Data.Gameplay.Ai.TaskType.LIFT_PERSON_PLAYER_ORDER;
#endif
    }
}
