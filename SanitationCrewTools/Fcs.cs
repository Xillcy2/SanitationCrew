using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace SanitationCrewTools;

/// <summary>Building our records as Meitou's own <see cref="FcsRecord"/> (merged game records are read-only).</summary>
static class Fcs
{
    /// <summary>A new record of ours.</summary>
    public static FcsRecord New(FcsRecordType type, string id, string name) => new() { Type = (int)type, StringId = id, Name = name, Flags = 0 };

    /// <summary>A full copy of a merged vanilla record under a new id and name: every field, reference list and instance.</summary>
    public static FcsRecord Copy(GameRecord from, string id, string name)
    {
        var r = New(from.Type, id, name);
        foreach (var (k, v) in from.Bools) r.Bools[k] = v;
        foreach (var (k, v) in from.Floats) r.Floats[k] = v;
        foreach (var (k, v) in from.Ints) r.Ints[k] = v;
#if MEITOU_MODERN
        foreach (var (k, v) in from.Vector3S) r.Vector3S[k] = v;   // the modern game's naming pass: Vector3s became Vector3S
        foreach (var (k, v) in from.Vector4S) r.Vector4S[k] = v;
#else
        foreach (var (k, v) in from.Vector3s) r.Vector3s[k] = v;
        foreach (var (k, v) in from.Vector4s) r.Vector4s[k] = v;
#endif
        foreach (var (k, v) in from.Strings) r.Strings[k] = v;
        foreach (var (k, v) in from.Filenames) r.Filenames[k] = v;
        foreach (string list in from.ReferenceLists)
        {
            var refs = from.GetReferences(list).Select(g => new FcsReference(g.TargetStringId, g.Values.Value0, g.Values.Value1, g.Values.Value2)).ToList();
            if (refs.Count > 0) r.References[list] = refs;
        }
        foreach (var inst in from.Instances.Values.Where(i => !i.IsCleared))
        {
            var fi = new FcsInstance { Id = inst.Id, Target = inst.Target, Position = inst.Position, Rotation = inst.Rotation };
            fi.States.AddRange(inst.States);
            r.Instances.Add(fi);
        }
        return r;
    }

    /// <summary>An edit of an existing record (flags: modified, not renamed): only what is set on it changes; reference entries merge by target.</summary>
    public static FcsRecord Edit(GameRecord of) => new() { Type = (int)of.Type, StringId = of.StringId, Name = of.Name, Flags = 1 };

    public static void Set(this FcsRecord r, string list, params (string Target, int V0, int V1, int V2)[] refs) =>
        r.References[list] = [.. refs.Select(x => new FcsReference(x.Target, x.V0, x.V1, x.V2))];

    public static void Add(this FcsRecord r, string list, string target, int v0 = 0, int v1 = 0, int v2 = 0)
    {
        if (!r.References.TryGetValue(list, out var l)) r.References[list] = l = [];
        l.RemoveAll(x => x.TargetStringId == target);
        l.Add(new FcsReference(target, v0, v1, v2));
    }

    /// <summary>A yaw (degrees, about +Y) as the editor writes it.</summary>
    public static Quaternion Yaw(double degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(degrees * Math.PI / 180));

    /// <summary>The yaw (degrees) of a rotation about +Y.</summary>
    public static double YawOf(Quaternion q) => 2 * Math.Atan2(q.Y, q.W) * 180 / Math.PI;
}
