using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Items;
using Meitou.Simulation.Trading;

namespace SanitationCrew.Game;

/// <summary>
/// Every private/internal game member the mod patches or calls by name (installed nightly 9916195), with the newer master's type names as
/// fallbacks (research 01 §9, 04 header). Guard members are required: without them the mod is off (never spawn a crew that can be hurt).
/// </summary>
static class Hooks
{
    static Type? TypeOf(params string[] names) => names.Select(AccessTools.TypeByName).FirstOrDefault(t => t is not null);
    static MethodInfo? In(Type? t, string name, Type[]? args = null) => t is null ? null : args is null ? AccessTools.Method(t, name) : AccessTools.Method(t, name, args);
    /// <summary>The method on the first of <paramref name="types"/> that has it: for a member that moved to another class while the old class stays
    /// (<see cref="TypeOf"/> would stop at the old class and find nothing).</summary>
    static MethodInfo? FirstIn(string[] types, string name, Type[] args) =>
        types.Select(AccessTools.TypeByName).Select(t => In(t, name, args)).FirstOrDefault(m => m is not null);

    /// <summary>The method <paramref name="name"/> of <paramref name="t"/> whose parameters start with <paramref name="args"/> and whose others are all
    /// optional: a game that added a trailing optional parameter (0.22.2-nightly.20261123: <c>CombatSystem.Engage(..., TaskType? ordered = null)</c>)
    /// keeps the member the mod patches. The exact signature first, so older games bind as before.</summary>
    static MethodInfo? WithOptionalTail(Type t, string name, Type[] args) =>
        In(t, name, args) ?? AccessTools.GetDeclaredMethods(t).FirstOrDefault(m => m.Name == name && m.GetParameters() is var ps && ps.Length > args.Length
            && ps.Take(args.Length).Select(p => p.ParameterType).SequenceEqual(args) && ps.Skip(args.Length).All(p => p.IsOptional));

    // ---- Guard (required) ----
    internal static readonly MethodInfo? Engage = WithOptionalTail(typeof(CombatSystem), "Engage", [typeof(World), typeof(CharacterTable), typeof(CharacterId), typeof(AttackOrder), typeof(int)]);
    internal static readonly MethodInfo? Apply = In(typeof(CombatSystem), "Apply", [typeof(World), typeof(Effect).MakeByRefType()]);
    internal static readonly MethodInfo? BoltHit = In(typeof(CombatSystem), "BoltHit");
    internal static readonly MethodInfo? ChooseTarget = In(typeof(CombatSystem), "ChooseTarget");
    internal static readonly MethodInfo? FindFoe = In(TypeOf("Meitou.Simulation.AggroSystem", "Meitou.Simulation.Aggro.AggroSystem"), "FindFoe");
    internal static readonly MethodInfo? Strike = In(typeof(CarrySystem), "Strike", [typeof(World), typeof(CharacterTable), typeof(int), typeof(int)]);
    internal static readonly MethodInfo? BeginPickUp = In(typeof(CarrySystem), "BeginPickUp");
    internal static readonly MethodInfo? ApplyHit = In(typeof(MedicalState), "ApplyHit");

    // ---- other parts ----
    internal static readonly MethodInfo? Refill = In(typeof(TradeSystem), "Refill", [typeof(World), typeof(Squad), typeof(Shop), typeof(Meitou.Data.Gameplay.SquadTemplate)]);
    /// <summary>A right click on an item of a player character's own window: PlayerSystem's own private method up to 0.17.2; from 0.17.3 an internal
    /// instance method of its <c>QuickMoves</c> part (QuickMoves.cs:25, called from PlayerSystem.ApplyActionCommand in Inputs, same body).</summary>
    internal static readonly MethodInfo? QuickMove = FirstIn(["Meitou.Simulation.PlayerSystem", "Meitou.Simulation.Player.PlayerSystem", "Meitou.Simulation.Player.QuickMoves"],
        "QuickMove", [typeof(World), typeof(QuickMoveItem)]);
    internal static readonly MethodInfo? Drop = In(typeof(GroundItems), "Drop", [typeof(ItemInstance), typeof(Vector3), typeof(float), typeof(FallSource?)]);

    /// <summary>The menu host: PlayerInterface (installed) or ContextMenuWindow (master).</summary>
    internal static readonly Type? VerbsHost = new[] { "Meitou.Game.PlayerInterface", "Meitou.Game.Ui.ContextMenuWindow" }
        .Select(AccessTools.TypeByName).FirstOrDefault(t => t is not null && AccessTools.Method(t, "Verbs", [typeof(CharacterSnapshot)]) is not null);
    internal static readonly MethodInfo? Verbs = In(VerbsHost, "Verbs", [typeof(CharacterSnapshot)]);
#if MEITOU_MODERN
    /// <summary>
    /// The modern game (0.17.2-nightly.20261109 on): Verbs is on <c>Meitou.Game.Ui.ContextMenuWindow</c> (ContextMenuWindow.cs:162), made with its
    /// <c>PlayerInterface</c> (<c>sealed class ContextMenuWindow(PlayerInterface player)</c>), while <c>internal SelectedIds()</c> stays on PlayerInterface
    /// (PlayerInterface.cs:219). The window keeps its owner in the field the compiler makes for the captured parameter: found by its type, not its name.
    /// </summary>
    static readonly Type? Player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
    /// <summary>The menu host's PlayerInterface field (null when the host is PlayerInterface itself, or when the window has no such field).</summary>
    static readonly FieldInfo? MenuPlayer = VerbsHost is null || Player is null || VerbsHost == Player ? null
        : AccessTools.GetDeclaredFields(VerbsHost).FirstOrDefault(f => !f.IsStatic && f.FieldType == Player);
    /// <summary>PlayerInterface's <c>SelectedIds()</c>, only when a menu host can reach its PlayerInterface (<see cref="SelectionOf"/>).</summary>
    internal static readonly MethodInfo? SelectedIds = VerbsHost is not null && (VerbsHost == Player || MenuPlayer is not null) ? In(Player, "SelectedIds", []) : null;
    /// <summary>Whom <see cref="SelectedIds"/> is called on for a menu host: the host itself when it is the PlayerInterface, else its owner.</summary>
    internal static object? SelectionOf(object host) => VerbsHost == Player ? host : MenuPlayer?.GetValue(host);
#else
    /// <summary>Private <c>IReadOnlyList&lt;CharacterId&gt; SelectedIds()</c> (PlayerInterface.cs:37); on master the same method on the menu window or its owner.</summary>
    internal static readonly MethodInfo? SelectedIds = In(VerbsHost, "SelectedIds", []);
#endif

    internal static readonly (string Name, MethodInfo? Member)[] Guard =
    [
        ("CombatSystem.Engage", Engage), ("CombatSystem.Apply", Apply), ("CombatSystem.BoltHit", BoltHit), ("CombatSystem.ChooseTarget", ChooseTarget),
        ("AggroSystem.FindFoe", FindFoe), ("CarrySystem.Strike", Strike), ("CarrySystem.BeginPickUp", BeginPickUp), ("MedicalState.ApplyHit", ApplyHit),
    ];

    internal static IEnumerable<(string Name, MethodInfo? Member)> All =>
    [
        .. Guard, ("TradeSystem.Refill", Refill), ("QuickMove (PlayerSystem, or QuickMoves from 0.17.3)", QuickMove), ("GroundItems.Drop", Drop),
        ("Verbs(CharacterSnapshot)", Verbs), ("SelectedIds()", SelectedIds),
    ];

    internal static List<string> Missing(IEnumerable<(string Name, MethodInfo? Member)> needs) => needs.Where(n => n.Member is null).Select(n => n.Name).ToList();
}
