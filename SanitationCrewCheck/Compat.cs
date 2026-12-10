using System.Linq.Expressions;
using System.Reflection;
using Meitou.Data;
using Meitou.Simulation;

/// <summary>
/// The check's own calls into the game that changed shape on newer games, bound at run time so one check build runs on all of them
/// (0.22.2-nightly.20261123: <c>World.RunTick(bool publish = true, bool views = true)</c>, <c>GameDatabase.Load(LoadOrder, Action&lt;GameDatabase&gt;?
/// edit = null)</c>, no <c>CharacterCold.Engaged</c>). Each takes the method of that name whose extra parameters are all optional, with their defaults.
/// </summary>
static class Compat
{
    static Expression Default(ParameterInfo p)
    {
        object? v = p.HasDefaultValue ? p.DefaultValue : null;
        if (v is null || v is DBNull || v == Missing.Value) return Expression.Default(p.ParameterType);
        var type = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        if (type.IsEnum && v.GetType() != type) v = Enum.ToObject(type, v);
        return Expression.Convert(Expression.Constant(v, type), p.ParameterType);
    }

    /// <summary>A call of the public method <paramref name="name"/> on <paramref name="type"/> whose first parameters are <paramref name="given"/> and
    /// the rest optional (defaults), with the given arguments as the lambda's parameters (an instance first when not static).</summary>
    static TDelegate Bind<TDelegate>(Type type, string name, bool isStatic, params Type[] given) where TDelegate : Delegate
    {
        var flags = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
        var m = type.GetMethods(flags).Where(m => m.Name == name)
            .Select(m => (m, ps: m.GetParameters()))
            .Where(x => x.ps.Length >= given.Length && x.ps.Take(given.Length).Select(p => p.ParameterType).SequenceEqual(given) && x.ps.Skip(given.Length).All(p => p.IsOptional))
            .OrderBy(x => x.ps.Length).FirstOrDefault();
        if (m.m is null) throw new MissingMethodException(type.FullName, name);
        var self = isStatic ? null : Expression.Parameter(type, "self");
        var args = given.Select((t, i) => Expression.Parameter(t, "a" + i)).ToList();
        var all = args.Cast<Expression>().Concat(m.ps.Skip(given.Length).Select(Default)).ToArray();
        var call = isStatic ? Expression.Call(m.m, all) : Expression.Call(self, m.m, all);
        var pars = (self is null ? args : [self, .. args]).ToArray();
        return Expression.Lambda<TDelegate>(call, pars).Compile();
    }

    static readonly Action<World> runTick = Bind<Action<World>>(typeof(World), "RunTick", false);
    static readonly Func<LoadOrder, GameDatabase> load = Bind<Func<LoadOrder, GameDatabase>>(typeof(GameDatabase), "Load", true, typeof(LoadOrder));
    static readonly PropertyInfo? engaged = typeof(CharacterCold).GetProperty("Engaged");

    internal static void Tick(World world) => runTick(world);

    internal static GameDatabase Load(LoadOrder order) => load(order);

    /// <summary>Sets <c>Engaged</c> where the game has it (the AI then leaves the character alone); nothing on games without it.</summary>
    internal static void Engage(CharacterCold c) => engaged?.SetValue(c, true);
}
