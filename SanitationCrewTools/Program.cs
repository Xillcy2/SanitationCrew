using System.Reflection;
using SanitationCrewTools;

string meitou = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou");
// MEITOU_GAME_DIR, else the game this tool was built against (SanitationCrewTools.csproj bakes it in), else the newest installed.
string gameDir = Environment.GetEnvironmentVariable("MEITOU_GAME_DIR") is { Length: > 0 } env ? env
    : typeof(Fcs).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "MeitouGameDir")?.Value is { Length: > 0 } built ? built
    : Directory.GetDirectories(Path.Combine(meitou, "versions")).Order(StringComparer.OrdinalIgnoreCase).Last();
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string f = Path.Combine(gameDir, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(f) ? Assembly.LoadFrom(f) : null;
};
Console.WriteLine($"game: {gameDir}");
string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));   // SanitationCrewTools/bin/<layout>/Release/net10.0 -> mod folder
string outDir = Path.Combine(root, "out");
switch (args.FirstOrDefault())
{
    case "generate": new Generator(GameData.LoadBaseGame(), root, outDir).Run(); return 0;
    case "data": return DataCheck.Run(outDir);
    case "vendors": return Vendors.Run();
    case "items": return ItemList.Run(args.Skip(1).FirstOrDefault());
    default: Console.WriteLine("usage: SanitationCrewTools generate|data|vendors"); return 2;
}
