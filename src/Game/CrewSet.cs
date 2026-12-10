using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace SanitationCrew.Game;

/// <summary>
/// The crew units as one immutable snapshot (spec §5.6 "built in serial steps only; parallel hooks only read it"): slots, ids and the units'
/// MedicalState objects by reference (MedicalState knows no owner, research 03 §3 P4). Replaced whole by <see cref="Set"/>.
/// </summary>
sealed class CrewSet
{
    internal static volatile CrewSet Current = new([], [], []);

    readonly HashSet<int> slots;
    readonly HashSet<CharacterId> ids;
    readonly HashSet<MedicalState> medical;

    CrewSet(HashSet<int> slots, HashSet<CharacterId> ids, HashSet<MedicalState> medical) => (this.slots, this.ids, this.medical) = (slots, ids, medical);

    internal int Count => ids.Count;
    internal bool HasSlot(int slot) => slots.Count > 0 && slots.Contains(slot);
    internal bool HasId(CharacterId id) => ids.Count > 0 && ids.Contains(id);
    internal bool HasMedical(MedicalState? m) => m is not null && medical.Count > 0 && medical.Contains(m);

    /// <summary>No crew: a new world, a job's end or a fault. Serial phases or world build only.</summary>
    internal static void Clear() => Current = new CrewSet([], [], new HashSet<MedicalState>(ReferenceEqualityComparer.Instance));

    /// <summary>Serial phases only.</summary>
    internal static void Set(World world, IEnumerable<CharacterId> crew)
    {
        var t = world.Characters;
        var s = new HashSet<int>();
        var i = new HashSet<CharacterId>();
        var m = new HashSet<MedicalState>(ReferenceEqualityComparer.Instance);
        foreach (var id in crew)
            if (t.TryResolveNext(id, out int slot) && t.Cold(slot) is { } c)
            {
                s.Add(slot); i.Add(id);
                if (c.Medical is { } med) m.Add(med);
            }
        Current = new CrewSet(s, i, m);
    }
}
