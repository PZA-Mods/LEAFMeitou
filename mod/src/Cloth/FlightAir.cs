// FlightAir.cs - the air of flight for EVERY LEAF cape and cloth on Meitou (2026-11-30). Author: PZA. GPLv3 or later.
// The user, after flying with PZA's WASD & Controller Support: a LEAF cape like the Warlord's cloak "droops down due to gravity as it
// was never wired up to recognize and react as if you're flying". LEAF's cloth answers motion in the body's frame (the 2026-11-15
// drag frame), so at a steady 9-22 m/s it hangs as if standing. While WASD says this wearer flies or glides (WasdLink, WasdApi.Flight),
// leafcore's leaf_flight_air (ABI 23, CapeStep.h FlightAirPush) gives a wind push against the wearer's motion (0.2 x speed^2 m/s^2,
// capped at 4 g, 3D: a dive lifts the cloth), eased in and out over 0.4 s; the routes add it to their wind input. The cloth's own caps
// and hem guards are unchanged. WASD missing or the wearer on the ground: nothing is added.
using System.Numerics;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static unsafe class FlightAir
{
    public static long Calls, Pushing, Refused;
    static float s_lastPush;
    public static float LastPush => Volatile.Read(ref s_lastPush);

    public static LeafFlightAirTrack NewTrack() => new() { Size = (uint)sizeof(LeafFlightAirTrack) };

    /// <summary>The highest the auto-cloth lift cap may open in flight: level with the pins, never above (no cloth over the head).</summary>
    public const float FlightLiftDeg = 88f;
    /// <summary>The auto-cloth route's lift cap (LeafTuning.MaxLiftDeg: no cloth higher than this angle from straight down, seen from its
    /// pin) while the flight air is on (2026-11-30, the user: in flat flight the cloak "hangs down off the side" instead of trailing past
    /// the feet). A flat-flying body needs ~85-90 deg; the ground cap (70, against pack cloaks flipping at a sprint) held the Warlord
    /// cloak ~16 deg below level in the scratch probe, 88 lets it trail ~2 deg below. Eased by the flight weight (0 = the garment's own,
    /// exactly); a cap that is off (0) or already looser is left alone.</summary>
    public static float LiftCap(float baseDeg, float weight)
    {
        if (!(weight > 0f)) return baseDeg;
        if (!(baseDeg > 0f) || baseDeg >= FlightLiftDeg) return baseDeg;
        float w = weight > 1f ? 1f : weight;
        return baseDeg + (FlightLiftDeg - baseDeg) * w;
    }

    /// <summary>The push (scene units / s^2) for one step. mode / mps: WasdLink's answer for this wearer; worldPos: the wearer's world
    /// position (continuous, not the route's rebased origin); rot: its world rotation (the air comes from its front when the position
    /// does not move); upm: scene units per metre (10 x the node scale); gameDt: unscaled game seconds since the last step (0 = paused);
    /// divide: what the route multiplies its wind by afterwards (the cape's CapeWind; 1 for the auto-cloth route), so the cloth feels
    /// the same air either way. Never throws; junk -> zero.</summary>
    public static Vector3 Push(ref LeafFlightAirTrack track, int mode, float mps, Vector3 worldPos, Quaternion rot, float upm, float gameDt, float divide = 1f)
    {
        if (track.Size != (uint)sizeof(LeafFlightAirTrack)) track = NewTrack();
        bool flying = mode != LeafCore.FlyGround;
        if (!flying && track.Have == 0) return Vector3.Zero;   // never flown: nothing to ease out
        var fwd = Vector3.Transform(Vector3.UnitZ, rot);
        var input = new LeafFlightAirIn { Size = (uint)sizeof(LeafFlightAirIn), Flying = flying ? 1 : 0, Mps = flying ? mps : -1f, Upm = upm, Dt = gameDt };
        input.P[0] = worldPos.X; input.P[1] = worldPos.Y; input.P[2] = worldPos.Z;
        input.Fwd[0] = fwd.X; input.Fwd[1] = fwd.Y; input.Fwd[2] = fwd.Z;
        float* o = stackalloc float[3];
        Interlocked.Increment(ref Calls);
        int rc;
        fixed (LeafFlightAirTrack* t = &track) rc = LeafCore.leaf_flight_air(t, &input, o);
        if (rc != LeafCore.Ok) { Interlocked.Increment(ref Refused); return Vector3.Zero; }
        var v = new Vector3(o[0], o[1], o[2]);
        float d = float.IsFinite(divide) && divide > 0.25f ? divide : 0.25f;
        v /= d;
        if (!float.IsFinite(v.X + v.Y + v.Z)) return Vector3.Zero;
        if (v != Vector3.Zero) { Interlocked.Increment(ref Pushing); Volatile.Write(ref s_lastPush, v.Length()); }
        if (!flying && track.Weight <= 0f) track.Have = 0;   // eased out on the ground: back to "never flown" (no calls while walking)
        return v;
    }
}
