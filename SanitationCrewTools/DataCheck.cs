using Meitou.Data.Fcs;
using SanitationCrew;

namespace SanitationCrewTools;

/// <summary>Our generated records loaded with the owner's whole load order through Meitou's own loader: every reference resolves, no load issue names our file, the records are what the mod expects.</summary>
static class DataCheck
{
    public static int Run(string outDir)
    {
        int failed = 0;
        void Pass(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }
        string mod = Path.Combine(outDir, Ids.File);
        if (!File.Exists(mod)) { Console.WriteLine($"FAIL {mod} not found: run generate first"); return 1; }
        var g = GameData.Load(mod);
        var ours = FcsReader.ReadFile(mod).Records;
        var dangling = ours.SelectMany(r => r.References.SelectMany(l => l.Value.Select(x => (r, l.Key, x.TargetStringId))))
            .Where(x => g.Db.Find(x.TargetStringId) is null).Select(x => $"{x.r.Name}.{x.Key} -> {x.TargetStringId}").ToList();
        Pass(dangling.Count == 0, $"every reference of our {ours.Count} records resolves{(dangling.Count > 0 ? ": " + string.Join("; ", dangling.Take(5)) : "")}");
        var issues = g.Db.Issues.Where(i => i.File == Ids.File).ToList();
        Pass(issues.Count == 0, $"no load issue names {Ids.File}{(issues.Count > 0 ? ": " + string.Join("; ", issues.Take(3).Select(i => i.Kind)) : "")}");
        Pass(Ids.Items.All(id => g.Db.Find(id)?.Type == RecordTypes.Item), "3 items");
        string kenshi = GameData.KenshiFolder();
        var looks = Ids.Items.Select(id => g.Db.Find(id)).Select(r => (Name: r?.Name ?? "?", Mesh: (r is not null && r.Filenames.TryGetValue("mesh", out var m) ? m : ""), Icon: (r is not null && r.Filenames.TryGetValue("icon", out var ic) ? ic : ""))).ToList();
        foreach (var l in looks)
            Pass(l.Mesh.Length > 0 && l.Icon.Length > 0 && File.Exists(Path.Combine(kenshi, l.Mesh.Replace('\\', '/').TrimStart('.', '/')))
                && File.Exists(Path.Combine(kenshi, l.Icon.Replace('\\', '/').TrimStart('.', '/'))), $"{l.Name}: model {l.Mesh} and icon {l.Icon} exist");
        Pass(looks.Select(l => l.Mesh).Distinct().Count() == looks.Count && looks.Select(l => l.Icon).Distinct().Count() == looks.Count, "each item has its own model and icon");
        Pass(g.Db.Find(Ids.Faction) is { Type: RecordTypes.Faction } f && f.GetBool("not real"), "faction is not real");
        foreach (var id in Ids.Characters)
        {
            var c = g.Db.Find(id);
            Pass(c is { Type: RecordTypes.Character } && !c.GetBool("named") && c.GetReferences("race").Count() == 1
                && c.GetReferences("faction").Single().TargetStringId == Ids.Faction && !c.GetReferences("weapons").Any() && !c.GetReferences("backpack").Any(),
                $"{c?.Name ?? id}: one race, our faction, no name roll, no weapons or bag");
        }
        foreach (var id in new[] { Ids.RaceRobot, Ids.RaceDrone })
        {
            var r = g.Db.Find(id);
            Pass(r is { Type: RecordTypes.Race } && Enumerable.Range(0, 5).All(i => r.GetInt($"weather immunity{i}") == i + 1) && r.GetBool("carriable"),
                $"{r?.Name ?? id}: immune to weather kinds 1-5");
        }
        Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }
}
