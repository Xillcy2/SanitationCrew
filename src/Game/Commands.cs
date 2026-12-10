using System.Numerics;
using Meitou.Simulation;

namespace SanitationCrew.Game;

/// <summary>The corpse verb's call (host thread → next tick): the selected character uses one of its crew items.</summary>
public sealed record CallCrewCommand(CharacterId Caller) : SimCommand;

/// <summary>F10 debug: spawn and kill <see cref="Count"/> test corpses at <see cref="At"/>.</summary>
public sealed record TestCorpsesCommand(Vector3 At, int Count) : SimCommand;
