using Meitou.Content;
using Meitou.Data;

namespace SanitationCrewTools;

/// <summary>The player's game as Meitou loads it (records only): the base game, or the whole load order with our generated .mod in place of the installed one.</summary>
sealed class GameData
{
    public required GameDatabase Db { get; init; }
    public required LoadOrder Order { get; init; }

    public static string KenshiFolder()
    {
        if (Environment.GetEnvironmentVariable("KENSHI_DIR") is { Length: > 0 } env) return env;
        string launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "launcher.json");
        if (File.Exists(launcher) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(launcher)).RootElement.TryGetProperty("KenshiPath", out var p)
            && p.GetString() is { Length: > 0 } path) return path;
        return GameInstall.Locate()?.Root ?? throw new DirectoryNotFoundException("Kenshi folder not found: set KENSHI_DIR");
    }

    public static GameData LoadBaseGame() => Load(null, baseGame: true);

    public static GameData Load(string? withOurs = null, bool baseGame = false)
    {
        var install = GameInstall.Open(KenshiFolder());
        var order = baseGame ? LoadOrder.BaseGame(install) : LoadOrder.FromInstall(install);
        order.Entries.RemoveAll(e => e.Name.Equals(SanitationCrew.Ids.File, StringComparison.OrdinalIgnoreCase));
        if (withOurs is not null) order.Entries.Add(new LoadOrderEntry(SanitationCrew.Ids.File, withOurs));
        var db = GameDatabase.Load(order);
        Console.WriteLine($"loaded {order.Entries.Count} files ({(baseGame ? "base game" : withOurs is null ? "without ours" : "with ours")}): {db.Records.Count:N0} records");
        return new GameData { Db = db, Order = order };
    }
}
