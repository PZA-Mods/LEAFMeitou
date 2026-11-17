// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F (docs/beads-route.md): the bead items and the settings the bead step reads.
//
// TEMPORARY: the constants and Params below mirror LEAF\src\ChainRig.h / Settings.h (the plugin's defaults), because the bead glue is not in
// leafcore yet (docs/beads-route.md 6b). When the LEAF session's BeadStep.h is committed and WP-0 wraps it as leaf_beads_step, this file keeps
// only the item names and the page toggles; the rest goes.
namespace PZA.LEAF.Meitou.Beads;

/// <summary>Which bead item a look wears.</summary>
public enum BeadKind { Radiant = 1, Prayer = 2 }

public static class BeadItems
{
    // ChainRig.h:29-33: an item is a bead item by its string id or its name
    public const string RadiantId = "4-OkraniteRadiantBeads.mod", RadiantName = "Okranite Radiant Beads";
    public const string PrayerId = "4-OkranitePrayerBeads.mod", PrayerName = "Okranite Prayer Beads";
    public const string PrayerMeshPrefix = "okranite_beads_";          // okranite_beads_m.mesh / _f.mesh (the worn necklace)
    public const string RadiantStandIn = "okr_hidden.mesh";            // the Radiant's tiny hidden mesh: the R2 key of the injected part
    public const string MeshBeadA = "okb_bead_bone.mesh", MeshBeadB = "okb_bead_ochre.mesh", MeshMedallion = "okr_chain_medallion.mesh";
    public const string ModFolder = @".\mods\OkraniteRadiantBeads\";   // the bead and medallion meshes ship with the Radiant mod

    public static int Beads(BeadKind k) => k == BeadKind.Prayer ? 22 : 9;
    public static string Name(BeadKind k) => k == BeadKind.Prayer ? "prayer" : "radiant";
}

/// <summary>The plugin's tunables (ChainRig.h). TEMPORARY mirror, see the file header.</summary>
public static class BeadConst
{
    public const float HipX = 1.35f, HipY = 0.80f, HipZ = 1.30f;   // hang point from the pelvis, wearer frame (+Z front), model units
    public const int BeadCount = 9;
    public const float BeadSpacing = 0.145f, MedallionGap = 0.10f, BeadRadius = 0.07f, Stiffness = 0f;
    public const float Gravity = 9.81f, UnitsPerMetre = 10f;
    public const float HumanPelvisHeight = 9.95f, HumanThighLength = 4.47f, TorsoTopT = 0.4f;
    public const float RadTorso = 1.35f, RadPelvis = 1.25f, RadCalf = 0.50f, RadUpperArm = 0.45f, RadForearm = 0.38f;
    public const float RadPack = 1.2f, RadPackHalfWidth = 1.0f, RadPackUp = 0.9f;
    public const float AnchorMargin = 0.10f, HullSkin = 0.08f;
    public const int NeckN = 24;

    // ChainRig.cpp BB_* order and names
    public static readonly string[] BodyBones =
    [
        "Bip01 Pelvis", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Neck",
        "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot",
        "Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 L Hand", "Bip01 R UpperArm", "Bip01 R Forearm", "Bip01 R Hand",
    ];
    public const int Pelvis = 0, Spine1 = 1, Spine2 = 2, Neck = 3, LThigh = 4, LCalf = 5, LFoot = 6, RThigh = 7, RCalf = 8, RFoot = 9,
        LUpper = 10, LFore = 11, LHand = 12, RUpper = 13, RFore = 14, RHand = 15, BoneCount = 16;

    // capsule kinds (ChainRig.cpp CapKind) and layers
    public const int CkTorso = 0, CkPelvis = 1, CkLThigh = 2, CkRThigh = 3, CkLCalf = 4, CkRCalf = 5, CkLUpper = 6, CkRUpper = 7, CkLFore = 8, CkRFore = 9,
        CkPack = 10, CkCount = 11;
    public const int LayerSkin = 0, LayerBelt = 1, LayerOver = 2, LayerOutermost = 3;
}

/// <summary>The settings the bead step reads (Settings.h defaults; the user's LEAF.ini keys where read). TEMPORARY mirror of BeadStep.h Params.</summary>
public sealed class BeadParams
{
    public float Drag = 0.35f, GravityScale = 0.85f, ThighRadius = 0.62f;
    public bool LegCollision = true, GroundCollision = true, HullFit = true;
    public int BeadLayer = BeadConst.LayerOver;
    public float PrayerHold = 6f, PrayerLift = 0.15f, PrayerWind = 0.1f, PrayerGap = 0.03f;
    public int PrayerModel = 2;
    public float PrayerFreq = 2f, PrayerDamp = 0.35f, PrayerInertia = 0.15f, PrayerCarry = 0.85f, PrayerHang = 0f, PrayerSoftMid = 0f, PrayerSwingMax = 0.6f;
    public bool Inertia = true; public float InertiaTime = 0.2f;
}

/// <summary>Bead switches (read on the pose workers; written once at start and by the page).</summary>
public static class BeadConfig
{
    public static volatile bool On = true;
    /// <summary>The plugin's PrayerBeads (default 0 in Settings.h; the user's LEAF.ini has 1). Read from the LEAF.ini copy at start.</summary>
    public static volatile bool Prayer = true;
    public static BeadParams Params = new();
    public static string Source = "defaults";

    /// <summary>Reads the bead keys the plugin's LEAF.ini may set (the copy Leaf.IniCopy). Unknown or bad values keep the defaults.</summary>
    public static void FromIni(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Source = "defaults (no LEAF.ini copy)"; return; }
        var p = new BeadParams();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var seen = new List<string>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
            int sc = v.IndexOfAny([';', '#']); if (sc >= 0) v = v[..sc].Trim();
            bool F(float lo, float hi, ref float f) { if (float.TryParse(v, System.Globalization.NumberStyles.Float, inv, out var x) && x >= lo && x <= hi) { f = x; seen.Add(k); return true; } return false; }
            bool B(ref bool b) { if (v is "0" or "1") { b = v == "1"; seen.Add(k); return true; } return false; }
            float t; bool bb; int ii;
            switch (k)
            {
                case "PrayerBeads": bb = Prayer; if (B(ref bb)) Prayer = bb; break;
                case "LegCollision": B(ref p.LegCollision); break;
                case "GroundCollision": B(ref p.GroundCollision); break;
                case "HullFit": B(ref p.HullFit); break;
                case "BeadLayer": if (int.TryParse(v, out ii) && ii is >= 0 and <= 3) { p.BeadLayer = ii; seen.Add(k); } break;
                case "PrayerHold": F(0, 60, ref p.PrayerHold); break;
                case "PrayerLift": F(0, 2, ref p.PrayerLift); break;
                case "PrayerWind": F(0, 1, ref p.PrayerWind); break;
                case "PrayerGap": F(0, 1, ref p.PrayerGap); break;
                case "PrayerModel": t = p.PrayerModel; if (F(1, 2, ref t)) p.PrayerModel = (int)(t + 0.5f); break;
                case "PrayerFreq": F(0.2f, 10, ref p.PrayerFreq); break;
                case "PrayerDamp": F(0, 2, ref p.PrayerDamp); break;
                case "PrayerInertia": F(0, 1, ref p.PrayerInertia); break;
                case "PrayerCarry": F(0, 1, ref p.PrayerCarry); break;
                case "PrayerHang": F(0, 2, ref p.PrayerHang); break;
                case "PrayerSoftMid": F(0, 0.95f, ref p.PrayerSoftMid); break;
                case "PrayerSwingMax": F(0.6f, 6, ref p.PrayerSwingMax); break;
                case "Inertia": B(ref p.Inertia); break;
                case "InertiaTime": F(0, 1, ref p.InertiaTime); break;
            }
        }
        Params = p;
        Source = "LEAF.ini copy (" + (seen.Count == 0 ? "no bead keys" : string.Join(", ", seen.Distinct())) + "); drag / weight / leg radius at the plugin's defaults (Liveliness waits for WP-I)";
    }
}
