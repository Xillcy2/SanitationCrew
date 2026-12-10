using System.Numerics;
using SanitationCrew.Core;

namespace SanitationCrew.Tests;

public class SaveFileTests
{
    static SaveState Sample() => new()
    {
        CooldownEndHours = 123.5, Calls = 3, Collected = 47,
        Remaining = [new("1187-gamedata.base", new Vector3(1, 2, 3), 99.5), new("x", new Vector3(-4, 5, -6), -1)],
        Gear = [new GearRecord("rec", new Vector3(7, 8, 9), 10.25, true, false), new GearRecord("r2", Vector3.Zero, 1, false, true)],
        RaidsNoticed = [new RaidKey(3, 17), new RaidKey(5, 2)],
        RaidsPhaseTwo = [new RaidSince(new RaidKey(3, 17), 41.5)],
    };

    static SaveState Round(SaveState s)
    {
        var m = new MemoryStream();
        SaveFile.Write(m, s);
        m.Position = 0;
        return SaveFile.Read(m, out _);
    }

    [Fact]
    public void Round_trip()
    {
        var a = Sample(); var b = Round(a);
        Assert.Equal((a.CooldownEndHours, a.Calls, a.Collected), (b.CooldownEndHours, b.Calls, b.Collected));
        Assert.Equal(a.Remaining, b.Remaining);
        Assert.Equal(a.Gear, b.Gear);
        Assert.Equal(a.RaidsNoticed, b.RaidsNoticed);
        Assert.Equal(a.RaidsPhaseTwo, b.RaidsPhaseTwo);
    }

    /// <summary>A file written by version 1 of the mod (job section 1: no died hour; no raid section) still reads.</summary>
    [Fact]
    public void Version_one_file_still_reads()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, true))
        {
            w.Write(1); w.Write(2);
            static byte[] Body(Action<BinaryWriter> f) { var x = new MemoryStream(); using (var b = new BinaryWriter(x, System.Text.Encoding.UTF8, true)) { b.Write((byte)1); f(b); } return x.ToArray(); }
            var state = Body(b => { b.Write(5.0); b.Write(2); b.Write(9); });
            var job = Body(b => { b.Write(1); b.Write("rec"); b.Write(1f); b.Write(2f); b.Write(3f); });
            w.Write("state"); w.Write(state.Length); w.Write(state);
            w.Write("job"); w.Write(job.Length); w.Write(job);
        }
        m.Position = 0;
        var s = SaveFile.Read(m, out var problem);
        Assert.Null(problem);
        Assert.Equal((5.0, 2, 9), (s.CooldownEndHours, s.Calls, s.Collected));
        Assert.Equal([new SavedBody("rec", new Vector3(1, 2, 3), -1)], s.Remaining);   // died hour unknown
        Assert.Empty(s.RaidsNoticed);
    }

    [Fact] public void Empty_round_trip() => Assert.Empty(Round(new SaveState()).Remaining);

    [Fact]
    public void Newer_version_reads_empty_with_a_reason()
    {
        var m = new MemoryStream(); using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, true)) { w.Write(99); w.Write(0); }
        m.Position = 0;
        var s = SaveFile.Read(m, out var problem);
        Assert.Equal(0, s.Calls); Assert.NotNull(problem);
    }

    [Fact]
    public void Unknown_section_is_skipped()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, true))
        {
            w.Write(1); w.Write(2);
            w.Write("future"); w.Write(3); w.Write(new byte[] { 1, 2, 3 });
            var body = new MemoryStream(); using (var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true)) { bw.Write((byte)1); bw.Write(5.0); bw.Write(2); bw.Write(9); }
            w.Write("state"); w.Write((int)body.Length); w.Write(body.ToArray());
        }
        m.Position = 0;
        var s = SaveFile.Read(m, out var problem);
        Assert.Null(problem); Assert.Equal((5.0, 2, 9), (s.CooldownEndHours, s.Calls, s.Collected));
    }

    [Fact]
    public void Truncated_is_rejected_not_thrown()
    {
        var m = new MemoryStream(); using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, true)) { w.Write(1); w.Write(1); w.Write("state"); w.Write(100); }
        m.Position = 0;
        var s = SaveFile.Read(m, out var problem);
        Assert.NotNull(problem); Assert.Equal(0, s.Calls);
    }
}
