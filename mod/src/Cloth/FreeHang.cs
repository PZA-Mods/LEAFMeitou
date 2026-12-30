// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Free-hanging cloth on a hand rig (2026-12-28, for flags and banners; needs found by reading what banner mods had to work around, code our own):
//   leaf.json "preset": "banner"    nothing pulls the cloth or its tassels back to the modelled shape once the wearer moves or the wind blows
//                                   (a light pull at rest keeps a still flag tidy), and strong wind pushes harder than on a cape;
//   leaf.json "when_down": "hang"   a fallen, carried, bedded or working wearer's cloth keeps simulating (limp, no wind while down) instead of
//                                   snapping to its modelled shape; it sleeps once settled and only a few wearers simulate this way at a time.
// Items without these keys are untouched.
using System.Numerics;

namespace PZA.LEAF.Meitou.Cloth;

public static class FreeHang
{
    public const string Banner = "banner", Hang = "hang";

    // ---- the banner preset
    /// <summary>The cloth's share of the air when the item gives no "air": more bunches a flag up under its bar at a run (seen in PZA Sandbox, 2026-12-28).</summary>
    public const float Air = 0.12f;
    /// <summary>The pull to the modelled shape (per 1/60 s) of a wearer who stands in still air; gone at FreeMps, or in a push of FreePush.</summary>
    public const float RestHold = 0.004f, FreeMps = 2f, FreePush = 25f;
    /// <summary>The wind's push is multiplied by up to MaxGain, growing from PushFrom to PushFull (units / s^2 at node scale 1).</summary>
    public const float MaxGain = 3f, PushFrom = 15f, PushFull = 75f;

    static float Ramp(float v, float lo, float hi) { float t = Math.Clamp((v - lo) / (hi - lo), 0f, 1f); return t * t * (3f - 2f * t); }

    public static float Hold(float mps, float push) =>
        float.IsFinite(mps + push) ? RestHold * (1f - Ramp(mps, 0f, FreeMps)) * (1f - Ramp(push, 0f, FreePush)) : 0f;

    public static float WindGain(float push) => float.IsFinite(push) ? 1f + (MaxGain - 1f) * Ramp(push, PushFrom, PushFull) : 1f;

    // ---- when_down
    /// <summary>The reasons a wearer's cloth is put away that a "hang" item keeps simulating through.</summary>
    public static bool Covers(int rule) => rule is Rule.Dead or Rule.Down or Rule.Ragdoll or Rule.Carried or Rule.Bed or Rule.Machine or Rule.CopyWait or Rule.Lying;
    /// <summary>The wearer is off their feet: no wind, and the cloth may go to sleep.</summary>
    public static bool Limp(int rule) => rule is Rule.Dead or Rule.Down or Rule.Ragdoll or Rule.Carried or Rule.Bed;

    /// <summary>At most this many fallen wearers' cloths step in one frame; the others go along with the body until it is their turn.</summary>
    public const int Budget = 6;
    static uint s_frame; static int s_used; static readonly object s_lock = new();
    public static bool Take(uint frame)
    {
        lock (s_lock)
        {
            if (frame != s_frame) { s_frame = frame; s_used = 0; }
            return s_used++ < Budget;
        }
    }

    /// <summary>One wearer's settling: asleep once neither body nor cloth moved more than Still for Quiet game seconds, or after Longest seconds down
    /// with a still body. A body that moves (picked up, thrown, getting up) wakes it.</summary>
    public struct Settle
    {
        public const float Still = 0.03f, Wake = 0.35f, Quiet = 1f, Longest = 10f;
        public bool Asleep; float _down, _quiet; Vector3 _body0, _body1; bool _have;

        /// <summary>a, b: two places on the body in world space; cloth: how far the cloth's fastest cell moved in this step; dt: game seconds.</summary>
        public bool Step(Vector3 a, Vector3 b, float cloth, float dt)
        {
            float moved = _have ? MathF.Max(Vector3.Distance(a, _body0), Vector3.Distance(b, _body1)) : float.MaxValue;
            if (Asleep)
            {
                if (moved <= Wake) return true;
                this = default; _body0 = a; _body1 = b; _have = true; return false;
            }
            _down += dt;
            if (moved > Still) { _body0 = a; _body1 = b; _have = true; _quiet = 0; if (moved > Wake) _down = 0; }
            else if (cloth > Still) _quiet = 0;
            else _quiet += dt;
            if (_quiet >= Quiet || _down >= Longest) { Asleep = true; _body0 = a; _body1 = b; }
            return Asleep;
        }
    }

    public static long Hung, Slept;   // wearer-frames simulated while down; cloths gone to sleep (the 60 s line)
}
