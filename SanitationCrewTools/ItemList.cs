using Meitou.Data.Fcs;

namespace SanitationCrewTools;

/// <summary>Lists the base game's ITEM records with their model and icon files, to pick a look for our items.</summary>
static class ItemList
{
    public static int Run(string? filter)
    {
        var g = GameData.LoadBaseGame();
        foreach (var r in g.Db.OfType(RecordTypes.Item).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (filter is not null && !r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            string files = string.Join(" | ", r.Filenames.Where(kv => !string.IsNullOrEmpty(kv.Value)).Select(kv => $"{kv.Key}={kv.Value}"));
            r.Ints.TryGetValue("value", out int v);
            Console.WriteLine($"{r.StringId}\t{r.Name}\tvalue {v}\t{files}");
        }
        return 0;
    }
}
