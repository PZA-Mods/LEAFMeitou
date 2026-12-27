// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The game's internal types and members LEAF reaches, looked up ONCE by name (MeitouClient 0.20.1, read in the clone at ae1a402,
// docs/rig-patch.md). Every lookup is checked at load: a missing one turns LEAF off with a line naming it, never a crash later.
// Field access goes through Harmony's FieldRefAccess (compiled accessors), so the per-frame paths do no reflection.
// PARTIAL (WP-B, 2026-11-16): each work package adds its own lookups in GameAccess.<Area>.cs (checklist 3.1); this file keeps the W4 core.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using PZA.MeitouUi;

namespace PZA.LEAF.Meitou.Game;

public static partial class GameAccess
{
    public const string NsChars = "Meitou.Game.Rendering.Characters.";
    public const string NsFrame = "Meitou.Game.Rendering.Frame.";

    public static Type CharacterRenderer = null!, CharState = null!, CharacterContent = null!, CharacterAsset = null!, GameHost = null!, CharacterDrawList = null!,
        DevConsoleHost = null!;

    // CharacterRenderer
    public static AccessTools.FieldRef<object, System.Collections.IDictionary> RendererStates = null!;   // Dictionary<long, CharState> _states
    // CharState
    public static AccessTools.FieldRef<object, Matrix4x4[]> StateBones = null!, StatePrevious = null!;
    public static AccessTools.FieldRef<object, Matrix4x4> StateWorld = null!;
    public static AccessTools.FieldRef<object, object?> StateAsset = null!;
    public static AccessTools.FieldRef<object, long> StatePosed = null!;
    public static AccessTools.FieldRef<object, BonePose?> StatePosedRagdoll = null!;   // the ragdoll bones the last pose used (null: none)
    // CharacterAsset
    public static AccessTools.FieldRef<object, SkeletonRig> AssetRig = null!;
    public static AccessTools.FieldRef<object, BodyShapeData?> AssetShape = null!;
    public static AccessTools.FieldRef<object, CharacterAppearance> AssetAppearance = null!;
    public static AccessTools.FieldRef<object, List<(LayerDef Def, float Time)>> AssetFixed = null!;
    public static AccessTools.FieldRef<object, bool> AssetIsIcon = null!;
    // CharacterContent
    public static PropertyInfo ContentRigs = null!;   // CharacterRigs Rigs { get; }
    public static PropertyInfo ContentMessages = null!;   // List<string> Messages { get; }
    // GameHost
    public static AccessTools.FieldRef<object, object> HostSession = null!, HostDevConsoleHost = null!;
    public static AccessTools.FieldRef<object, object?>? HostAgentChannel;
    // DevConsoleHost
    public static AccessTools.FieldRef<object, object> ConsoleHostConsole = null!;
    public static AccessTools.FieldRef<object, bool> ConsoleHostRegistered = null!;
    // AgentChannel
    // The agent test channel is a developer tool: OPTIONAL (2026-12-23). Meitou 0.46.0 replaced its folder (ControlDir) with a TCP socket (Socket),
    // and that one missing name kept all of LEAF off. Null = no channel here; the console prints the reply instead (HostPatches.Reply).
    public static AccessTools.FieldRef<object, string?>? ChannelControlData;
    static AccessTools.FieldRef<object, object?>? s_channelOpen;   // ControlDir up to 0.45, Socket since 0.46: non-null while the channel is on
    // SkeletonRig._linked (no public getter)
    public static FieldInfo? RigLinked;

    /// <summary>Resolves everything; returns the names that failed (empty = all there).</summary>
    public static List<string> Resolve()
    {
        var missing = new List<string>();
        var asm = typeof(global::Meitou.Modding.IMod).Assembly;
        Type T(string name)
        {
            var t = asm.GetType(name);
            if (t is null) missing.Add("type " + name);
            return t ?? typeof(object);
        }
        AccessTools.FieldRef<object, F> Fr<F>(Type t, string field)
        {
            var fi = AccessTools.Field(t, field);
            if (fi is null || !typeof(F).IsAssignableFrom(fi.FieldType) && !(fi.FieldType.IsValueType && fi.FieldType == typeof(F)))
            {
                missing.Add($"field {t.Name}.{field} ({(fi is null ? "absent" : fi.FieldType.Name)})");
                return null!;
            }
            return AccessTools.FieldRefAccess<F>(t, field);
        }

        CharacterRenderer = T(NsChars + "CharacterRenderer");
        CharState = T(NsChars + "CharacterRenderer+CharState");
        CharacterContent = T(NsChars + "CharacterContent");
        CharacterAsset = T(NsChars + "CharacterAsset");
        GameHost = T("Meitou.Game.GameHost");
        CharacterDrawList = T(NsFrame + "CharacterDrawList");
        DevConsoleHost = T("Meitou.Game.DevTools.DevConsoleHost");
        if (missing.Count > 0) return missing;

        var statesField = AccessTools.Field(CharacterRenderer, "_states");
        if (statesField is null || !typeof(System.Collections.IDictionary).IsAssignableFrom(statesField.FieldType)) missing.Add("field CharacterRenderer._states");
        else RendererStates = AccessTools.FieldRefAccess<System.Collections.IDictionary>(CharacterRenderer, "_states");

        StateBones = Fr<Matrix4x4[]>(CharState, "Bones");
        StatePrevious = Fr<Matrix4x4[]>(CharState, "Previous");
        StateWorld = Fr<Matrix4x4>(CharState, "World");
        StateAsset = Fr<object?>(CharState, "Asset");
        StatePosed = Fr<long>(CharState, "Posed");
        StatePosedRagdoll = Fr<BonePose?>(CharState, "PosedRagdoll");

        AssetRig = Fr<SkeletonRig>(CharacterAsset, "Rig");
        AssetShape = Fr<BodyShapeData?>(CharacterAsset, "Shape");
        AssetAppearance = Fr<CharacterAppearance>(CharacterAsset, "Appearance");
        AssetFixed = Fr<List<(LayerDef Def, float Time)>>(CharacterAsset, "Fixed");
        AssetIsIcon = Fr<bool>(CharacterAsset, "IsIcon");

        ContentRigs = AccessTools.Property(CharacterContent, "Rigs")!;
        if (ContentRigs is null || ContentRigs.PropertyType != typeof(CharacterRigs)) missing.Add("property CharacterContent.Rigs");
        ContentMessages = AccessTools.Property(CharacterContent, "Messages")!;
        if (ContentMessages is null) missing.Add("property CharacterContent.Messages");

        HostSession = Fr<object>(GameHost, "Session");
        HostDevConsoleHost = Fr<object>(GameHost, "DevConsoleHost");
        ConsoleHostConsole = Fr<object>(DevConsoleHost, "DevConsole");
        ConsoleHostRegistered = Fr<bool>(DevConsoleHost, "ConsoleRegistered");
        ResolveChannel();

        RigLinked = AccessTools.Field(typeof(SkeletonRig), "_linked");   // optional: a rebuilt list is the logged fallback
        return missing;
    }

    /// <summary>The agent test channel's lookups. Never in Resolve's missing list: without them only the machine-readable reply is lost.</summary>
    static void ResolveChannel()
    {
        HostAgentChannel = s_channelOpen = null;
        ChannelControlData = null;
        try
        {
            if (AccessTools.Field(GameHost, "AgentChannel") is not { } hostField || hostField.FieldType.IsValueType) return;
            var channel = hostField.FieldType;
            var open = AccessTools.Field(channel, "Socket") ?? AccessTools.Field(channel, "ControlDir");
            if (open is null || open.FieldType.IsValueType || AccessTools.Field(channel, "ControlData")?.FieldType != typeof(string)) return;
            var data = AccessTools.FieldRefAccess<string?>(channel, "ControlData");
            s_channelOpen = AccessTools.FieldRefAccess<object?>(channel, open.Name);
            HostAgentChannel = AccessTools.FieldRefAccess<object?>(GameHost, "AgentChannel");
            ChannelControlData = data;
        }
        catch (Exception) { HostAgentChannel = s_channelOpen = null; ChannelControlData = null; }
    }

    /// <summary>The host's agent channel while it is on (a test run); null in a normal game or when this Meitou has none LEAF knows.</summary>
    public static object? OpenChannel(object? host) =>
        host is not null && HostAgentChannel is { } get && s_channelOpen is { } on && get(host) is { } channel && on(channel) is not null ? channel : null;

    /// <summary>The draw-list fill named <paramref name="name"/> (FillDrawList, FillWorldDrawList), by shape: on GameHost up to Meitou 0.26.3-nightly.20261205,
    /// on the CharacterFeed in host.Characters since the nightly .2. Null when there is none.</summary>
    public static System.Reflection.MethodInfo? FindFill(string name) => PzaHostShape.Find(GameHost, name, [CharacterDrawList], out _);

    /// <summary>The GameHost behind a patched fill's instance (the host itself, or the character feed that holds it); null when not found.</summary>
    public static object? HostOf(object? instance) => PzaHostShape.HostOf(instance, GameHost);

    /// <summary>The draw key's character id, "c:slot.gen" (GameHost.DrawKey: ((slot &lt;&lt; 32 | gen) + 1) | epoch &lt;&lt; 56).</summary>
    public static (int Slot, uint Gen) KeyToId(long key)
    {
        long k = (key & ((1L << 55) - 1)) - 1;
        return ((int)((k >> 32) & 0x7FFFFF), unchecked((uint)k));
    }

    public static string IdText(long key)
    {
        if (key == long.MinValue) return "c:?";
        var (s, g) = KeyToId(key);
        return $"c:{s}.{g}";
    }
}
