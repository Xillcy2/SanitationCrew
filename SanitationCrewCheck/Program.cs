using System.Reflection;
using HarmonyLib;
using SanitationCrew.Game;
using SanitationCrew.Patches;

int failed = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }

string mode = args.FirstOrDefault() ?? "all";
string gameDir = Path.GetDirectoryName(typeof(Meitou.Simulation.World).Assembly.Location)!;
// The game this check was built against (SanitationCrewCheck.csproj bakes it in: a classic build may target 0.17.1 while a newer game is installed),
// else the newest installed; MEITOU_GAME_DIR overrides both.
string? built = typeof(SimCheck).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "MeitouGameDir")?.Value;
string client = Path.Combine(Environment.GetEnvironmentVariable("MEITOU_GAME_DIR") ?? (built is { Length: > 0 } ? built : Directory.GetDirectories(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "versions")).Order(StringComparer.OrdinalIgnoreCase).Last()), "MeitouClient.dll");
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string f = Path.Combine(Path.GetDirectoryName(client)!, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(f) ? Assembly.LoadFrom(f) : null;
};
Assembly.LoadFrom(client);   // the interface (Verbs, SelectedIds) lives in MeitouClient.dll, looked up by name

if (mode is "hooks" or "all")
{
    foreach (var (name, member) in Hooks.All) Check(member is not null, $"{name} {(member is null ? "MISSING" : "found")}");
    // Shop stock goes in through Inventory.Add, whose signature changed in 0.20.0 (SanitationCrew.Game.InventoryAdd binds the running game's).
    Check(SanitationCrew.Game.InventoryAdd.Form() != "none", $"Inventory.{SanitationCrew.Game.InventoryAdd.Form()} found");
#if MEITOU_MODERN
    // The corpse verb on the modern game: from the menu window to the PlayerInterface whose SelectedIds() it calls (Hooks.SelectionOf). A window made
    // round a placeholder PlayerInterface must give that one back.
    try
    {
        var playerType = AccessTools.TypeByName("Meitou.Game.PlayerInterface")!;
        object owner = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(playerType);
        object window = Hooks.VerbsHost == playerType ? owner
            : Activator.CreateInstance(Hooks.VerbsHost!, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [owner], null)!;
        Check(ReferenceEquals(Hooks.SelectionOf(window), owner), $"the menu host {Hooks.VerbsHost!.Name} reaches its PlayerInterface for SelectedIds()");
    }
    catch (Exception e) { Check(false, $"menu host's PlayerInterface: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}"); }
#endif
    var harmony = new Harmony("SanitationCrewCheck");
    try
    {
        bool ok = Parts.InstallAll(harmony, line => Console.WriteLine("     " + line));
        Check(ok && Parts.Off.Count == 0, $"every part applied: {Parts.Summary}");
        foreach (var m in harmony.GetPatchedMethods()) Console.WriteLine($"     patched {m.DeclaringType?.Name}.{m.Name}");
    }
    catch (Exception e) { Check(false, $"patches: {e.GetType().Name}: {e.Message}"); }
    finally { harmony.UnpatchAll("SanitationCrewCheck"); }
    Check(!harmony.GetPatchedMethods().Any(), "every patch removed");
}

if (mode is "settings" or "all")
{
    try
    {
        var group = (Meitou.Modding.ModSettingsGroup)Activator.CreateInstance(typeof(Meitou.Modding.ModSettingsGroup),
            BindingFlags.Instance | BindingFlags.NonPublic, null, ["SanitationCrew", "Sanitation Crew", new SanitationCrew.SettingsPage()], null)!;
        Check(group.Settings.Count == 17 && group.Settings.All(x => x.IsDefault),
            $"settings page valid: {group.Settings.Count} settings ({string.Join(", ", group.Settings.Select(x => $"{x.Key}={x.Text}"))})");
        foreach (var x in group.Settings.Where(x => x.Kind == Meitou.Modding.ModSettingKind.List))
            Check(x.Choice >= 0, $"list '{x.Label}' shows its default '{x.Text}' as one of {x.Options.Count} choices");
    }
    catch (Exception e) { Check(false, $"settings page: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}"); }
}

if (mode is "sim" or "all") SimCheck.Run(Check);

Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
