// LEAF for Meitou: names inside LEAF that a published mod finds by reflection (author PZA, GPLv3 or later). Never shipped.
// Sashimono: Banners of the Wasteland 1.6 (Workshop 3863974625) works around LEAF's gaps this way until LeafApi offers the same
// (handoff docs/leaf-free-hanging-plan-2026-12-28.md). A FAIL here means its banners move worse with this build: tell its author first.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Native;

static partial class LeafCheck
{
    static void NeighboursCheck()
    {
        Console.WriteLine("== Names inside LEAF that Sashimono 1.6 uses");
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var asm = typeof(CapeChar).Assembly;
        var gone = new List<string>();
        void Want(bool there, string what) { if (!there) gone.Add(what); }
        Type? T(string name) { var t = asm.GetType("PZA.LEAF.Meitou." + name); Want(t is not null, name); return t; }
        void Field(Type? t, string name, Type? type = null) => Want(t?.GetField(name, Any) is { } f && (type is null || f.FieldType == type), $"{t?.Name}.{name}");
        void Struct(Type? t, params string[] fields) { foreach (var f in fields) Want(t?.GetField(f, Any)?.FieldType == typeof(float) || f == "GroundCollision" && t?.GetField(f, Any)?.FieldType == typeof(int), $"{t?.Name}.{f}"); }

        var cape = T("Cloth.CapeChar"); var rules = T("Cloth.LeafJsonRules"); var clock = T("Cloth.ClothClock"); var states = T("Cloth.States");
        var ini = T("Native.LeafCapeIni"); var feel = T("Native.LeafCapeParams"); var xpbd = T("Native.LeafXpbdParams");
        Field(rules, "SourcesOverride", typeof(Func<IEnumerable<(string, string)>>));
        Want(rules?.GetMethod("ResetForCheck", Any, Type.EmptyTypes) is not null, "LeafJsonRules.ResetForCheck()");
        Want(rules?.GetMethod("Sources", Any, Type.EmptyTypes)?.ReturnType == typeof(IEnumerable<(string, string)>), "LeafJsonRules.Sources()");

        var stepMethod = cape?.GetMethod("Step", Any);
        var step = stepMethod?.GetParameters();
        Want(step is { Length: 6 } && step[0].ParameterType == typeof(Matrix4x4[]) && step[2].ParameterType == typeof(Matrix4x4).MakeByRefType(), "CapeChar.Step(bones, previous, in world, ...) with 6 parameters");
        Want(cape?.GetMethod("StepExtra", Any) is null, "CapeChar.StepExtra absent (Step is the single entry point)");
        Want(cape?.GetMethod("Hold", Any, [typeof(Matrix4x4[])]) is not null, "CapeChar.Hold(Matrix4x4[])");
        var frameMethod = cape?.GetMethod("StepFn", Any);
        var frame = frameMethod?.GetParameters();
        Want(frame is { Length: 7 } && frame[5].ParameterType == typeof(Matrix4x4[]) && frame[6].ParameterType == typeof(Matrix4x4).MakeByRefType(), "CapeChar.StepFn(state, asset, ext, seg, bones, previous, in world)");
        var hangMethod = cape?.GetMethod("HangStep", Any);
        static bool Calls(MethodInfo? caller, MethodInfo? target) =>
            caller is not null && target is not null && PatchProcessor.GetOriginalInstructions(caller).Any(i => Equals(i.operand, target));
        Want(Calls(frameMethod, stepMethod), "CapeChar.StepFn calls CapeChar.Step directly");
        Want(Calls(frameMethod, hangMethod), "CapeChar.StepFn calls CapeChar.HangStep directly");
        Want(Calls(hangMethod, stepMethod), "CapeChar.HangStep calls CapeChar.Step directly");
        Want(cape?.GetMethod("Settings", Any)?.ReturnType == ini && ini is not null, "CapeChar.Settings -> LeafCapeIni");
        Field(cape, "Written"); Field(cape, "Off", typeof(bool)); Field(cape, "_extraKey"); Field(cape, "_solver", typeof(int)); Field(cape, "_tLast", typeof(double));
        Field(cape, "WorldWindFor", typeof(Func<object, Vector3, float, Vector3>));
        if (xpbd is not null) Field(cape, "XpbdForCheck", typeof(Func<,>).MakeGenericType(xpbd, xpbd));
        foreach (var n in new[] { "Seg", "Ext" }) Want(cape?.GetField(n, Any) is not null || cape?.GetProperty(n, Any) is not null, "CapeChar." + n);

        Want(clock?.GetProperty("GameSeconds", Any)?.GetMethod?.ReturnType == typeof(double), "ClothClock.GameSeconds"); Field(clock, "s_gameSeconds", typeof(double));
        var view = clock?.GetMethod("Update", Any)?.GetParameters() is [var only] ? only.ParameterType.GetElementType() : null;
        Want(view is not null, "ClothClock.Update(in view)");
        Field(view, "Raw"); Field(view, "World", typeof(bool)); Field(view, "SimulationAlpha", typeof(float));

        Struct(ini, "CapeHold", "GroundCollision"); Struct(feel, "StrandHoldBody", "StrandDamp", "StrandAirDrag");
        Struct(xpbd, "GlobalDamp", "BendComp", "AngInertia", "Centrifugal", "ShearComp", "GustAmp", "GustHz");

        var gate = states?.GetMethod("Gate", Any)?.ReturnType;
        Want(gate is { IsValueType: true } && Marshal.OffsetOf(gate, "<Action>k__BackingField") == 0 && Marshal.OffsetOf(gate, "<Rule>k__BackingField") == 4, "States.Gate -> (Action, Rule) first");
        Want((int)ClothAction.Simulate == 0 && (int)ClothAction.Freeze == 1 && (int)ClothAction.Hide == 2 && (int)ClothAction.Reset == 3, "ClothAction's numbers");
        Want(Rule.Dead == 10 && Rule.Machine == 16 && Rule.CopyWait == 21 && Rule.BackFromHide == 22, "Rule's numbers");
        var slot = states?.GetField("s_slots", Any)?.FieldType.GetGenericArguments() is [_, var s] ? s : null;
        Want(slot is not null, "States.s_slots"); Field(slot, "Tier", typeof(int));
        Want(slot?.GetField("EvalIn", Any)?.FieldType.GetField("Carried", Any)?.FieldType == typeof(bool), "StateSlot.EvalIn.Carried");
        Check(gone.Count == 0, gone.Count == 0 ? "all there" : "gone or changed: " + string.Join("; ", gone));

        // Verify ExtraCapsNeedSet preserves applied capsules when Step is re-invoked with either the cached ExtraCapsBox (StepFn hot path)
        // or the published _extraKey tuple (Sashimono HeldCloth / LeafStep.Again with extra == null).
        var needSet = cape?.GetMethod("ExtraCapsNeedSet", Any);
        var boxType = asm.GetType("PZA.LEAF.Meitou.Cloth.ExtraCapsBox");
        var typedFactory = boxType?.GetMethod("Typed", Any);
        if (needSet is not null && boxType is not null && typedFactory is not null)
        {
            var key = new ExtraCapsKey(null, true, false, true);
            object published = (key.Caps, key.Backpack, key.Weapons);
            object applied = typedFactory.Invoke(null, [key, true, published])!;
            object?[] reuseArgs = [applied, applied, null, false, null, false];
            bool reuseNeed = (bool)needSet.Invoke(null, reuseArgs)!;
            Check(!reuseNeed && (bool)reuseArgs[3]!, "ExtraCapsNeedSet: cached ExtraCapsBox reuses capsules without resetting hasPack");

            object?[] restepArgs = [applied, published, null, false, null, false];
            bool restepNeed = (bool)needSet.Invoke(null, restepArgs)!;
            Check(!restepNeed && (bool)restepArgs[3]!, "ExtraCapsNeedSet: external _extraKey re-step (extra == null) keeps applied capsules");

            object?[] extArgs = [applied, published, Array.Empty<LeafBoneCap>(), false, null, true];
            bool extNeed = (bool)needSet.Invoke(null, extArgs)!;
            Check(extNeed && !(bool)extArgs[3]!, "ExtraCapsNeedSet: external _extraKey mutation triggers capsule update");
        }
    }
}
