// LEAF for Meitou: leave the game's small methods hookable for other code mods (author PZA, GPLv3 or later).
// A Harmony patch compiles the patched method at once, fully optimised, and the JIT then copies ("inlines") small methods it calls into it.
// A mod that starts after LEAF and hooks such a small method (the mesh lookup in CharacterContent, one line long) is then never called from
// the method LEAF patched. So before LEAF patches a method, the small game methods it calls are marked "do not inline", the same mark
// Harmony puts on a method it patches. No game code changes; without that switch in the game's Harmony it is skipped and logged.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace PZA.LEAF.Meitou.Patches;

public static class KeepHookable
{
    /// <summary>IL bytes up to which the JIT may inline (its own limit is 100).</summary>
    const int InlineMaxIl = 100;
    static readonly HashSet<MethodBase> s_done = [];
    static bool s_looked;
    static object? s_platform;
    static MethodInfo? s_off;
    static string? s_why;
    public static int Marked { get; private set; }

    public static string Summary => s_why is null ? $"kept hookable for other mods: {Marked} small game method(s) called by the patched ones"
                                                  : "small game methods not marked for other mods' hooks: " + s_why;

    public static bool Has(MethodBase m) => s_done.Contains(m);

    public static void Callees(MethodBase target)
    {
        try
        {
            if (!Ready()) return;
            foreach (var m in PatchProcessor.GetOriginalInstructions(target).Select(i => i.operand).OfType<MethodInfo>())
            {
                if (m.IsSpecialName || m.IsAbstract || m.ContainsGenericParameters || m.IsGenericMethod || m.DeclaringType is null or { IsGenericType: true }) continue;   // property reads stay fast
                if (m.DeclaringType.Assembly.GetName().Name?.StartsWith("Meitou", StringComparison.Ordinal) != true && m.DeclaringType.Assembly != target.DeclaringType?.Assembly) continue;
                if (m.GetMethodBody() is not { } body || body.GetILAsByteArray() is not { Length: <= InlineMaxIl } || !s_done.Add(m)) continue;
                if (s_off!.Invoke(s_platform, [m, m.MethodHandle]) is not false) Marked++;
            }
        }
        catch (Exception e) { s_why = e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message; }
    }

    static bool Ready()
    {
        if (s_looked) return s_off is not null;
        s_looked = true;
        var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MonoMod.Core.Platforms.PlatformTriple", false)).FirstOrDefault(x => x is not null);
        const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        s_platform = t?.GetProperty("Current", F)?.GetValue(null);
        s_off = t?.GetMethod("TryDisableInlining", F, [typeof(MethodBase), typeof(RuntimeMethodHandle)]);
        if (s_platform is null || s_off is null) { s_off = null; s_why = "this Harmony has no switch for it"; }
        return s_off is not null;
    }
}
