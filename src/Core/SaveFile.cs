using System.Numerics;
using System.Text;

namespace SanitationCrew.Core;

/// <summary>
/// A body of a job in progress, by record id and where it lay at save time (ids change on load), and the game hour it died (-1: unknown, a
/// version 1 save): the clock hold raises DiedTick, so the dropped-gear rule cannot read it back after a load.
/// </summary>
public readonly record struct SavedBody(string Record, Vector3 At, double DiedHour = -1);

/// <summary>What the mod keeps in a save.</summary>
public sealed class SaveState
{
    public double CooldownEndHours { get; set; }
    public int Calls { get; set; }
    public int Collected { get; set; }
    public List<SavedBody> Remaining { get; set; } = [];
    public List<GearRecord> Gear { get; set; } = [];
    /// <summary>Raids whose after-raid notice was given (so a finished raid does not notify again after a load).</summary>
    public List<RaidKey> RaidsNoticed { get; set; } = [];
    public List<RaidSince> RaidsPhaseTwo { get; set; } = [];
}

/// <summary>
/// File version, then named sections (name, length, bytes; each starts with its own version byte). Unknown sections, and sections newer than
/// this mod reads, are skipped. Version 2: the job section (2) keeps each body's died hour; a "raid" section. Version 1 files still read.
/// </summary>
public static class SaveFile
{
    const int FileVersion = 2;
    static readonly Dictionary<string, byte> SectionVersions = new() { ["state"] = 1, ["job"] = 2, ["gear"] = 1, ["raid"] = 1 };

    public static void Write(Stream stream, SaveState s)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(FileVersion);
        w.Write(4);
        Section(w, "state", b => { b.Write(s.CooldownEndHours); b.Write(s.Calls); b.Write(s.Collected); });
        Section(w, "job", b => { b.Write(s.Remaining.Count); foreach (var r in s.Remaining) { b.Write(r.Record); Vec(b, r.At); b.Write(r.DiedHour); } });
        Section(w, "gear", b =>
        {
            b.Write(s.Gear.Count);
            foreach (var g in s.Gear) { b.Write(g.Record); Vec(b, g.At); b.Write(g.Hour); b.Write((byte)((g.Player ? 1 : 0) | (g.Mod ? 2 : 0))); }
        });
        Section(w, "raid", b =>
        {
            b.Write(s.RaidsNoticed.Count);
            foreach (var k in s.RaidsNoticed) { b.Write(k.Faction); b.Write(k.Id); }
            b.Write(s.RaidsPhaseTwo.Count);
            foreach (var p in s.RaidsPhaseTwo) { b.Write(p.Raid.Faction); b.Write(p.Raid.Id); b.Write(p.Hour); }
        });
    }

    static void Vec(BinaryWriter b, Vector3 v) { b.Write(v.X); b.Write(v.Y); b.Write(v.Z); }
    static Vector3 Vec(BinaryReader b) => new(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());

    static void Section(BinaryWriter w, string name, Action<BinaryWriter> body)
    {
        var m = new MemoryStream();
        using (var b = new BinaryWriter(m, Encoding.UTF8, leaveOpen: true)) { b.Write(SectionVersions[name]); body(b); }
        w.Write(name);
        w.Write((int)m.Length);
        w.Write(m.GetBuffer(), 0, (int)m.Length);
    }

    /// <summary>The saved state; a newer, truncated or broken file gives a fresh state and <paramref name="problem"/> says why.</summary>
    public static SaveState Read(Stream stream, out string? problem)
    {
        problem = null;
        var s = new SaveState();
        try
        {
            using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() is var v and (< 1 or > FileVersion)) { problem = $"save data version {v} is not one this mod reads: starting fresh"; return s; }
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string name = r.ReadString();
                int length = r.ReadInt32();
                if (length < 1 || (stream.CanSeek && length > stream.Length - stream.Position)) throw new InvalidDataException($"section '{name}' length {length}");
                using var b = new BinaryReader(new MemoryStream(r.ReadBytes(length)), Encoding.UTF8);
                byte sv = b.ReadByte();
                if (!SectionVersions.TryGetValue(name, out byte known) || sv > known) continue;
                switch (name)
                {
                    case "state": s.CooldownEndHours = b.ReadDouble(); s.Calls = b.ReadInt32(); s.Collected = b.ReadInt32(); break;
                    case "job": for (int k = b.ReadInt32(); k > 0; k--) s.Remaining.Add(new SavedBody(b.ReadString(), Vec(b), sv >= 2 ? b.ReadDouble() : -1)); break;
                    case "gear":
                        for (int k = b.ReadInt32(); k > 0; k--)
                        {
                            string rec = b.ReadString(); var at = Vec(b); double h = b.ReadDouble(); byte f = b.ReadByte();
                            s.Gear.Add(new GearRecord(rec, at, h, (f & 1) != 0, (f & 2) != 0));
                        }
                        break;
                    case "raid":
                        for (int k = b.ReadInt32(); k > 0; k--) s.RaidsNoticed.Add(new RaidKey(b.ReadInt32(), b.ReadInt32()));
                        for (int k = b.ReadInt32(); k > 0; k--) s.RaidsPhaseTwo.Add(new RaidSince(new RaidKey(b.ReadInt32(), b.ReadInt32()), b.ReadDouble()));
                        break;
                }
            }
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException or IOException)
        {
            problem = $"save data unreadable ({e.Message}): starting fresh";
            return new SaveState();
        }
        return s;
    }
}
